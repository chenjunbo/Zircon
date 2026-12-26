using Silk.NET.Vulkan;
using System;
using System.Collections.Generic;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("ClientPlatformChecks")]

namespace Shared.Rendering.SilkVulkan
{
    /// <summary>
    /// Memory for Vulkan images and buffers, handed out in pieces of large blocks.
    /// Drivers limit how many vkAllocateMemory allocations may exist at once (often 4096 on Windows NVIDIA/AMD), and
    /// every sprite, text label, control texture and upload buffer took one: a long session ran out. Here a block of
    /// <see cref="BlockSize"/> serves many of them; a request bigger than half a block gets an allocation of its own.
    /// Images (optimal tiling) and buffers (linear) never share a block, so bufferImageGranularity needs no padding.
    /// Host-visible blocks are mapped once for their whole life.
    /// </summary>
    internal sealed unsafe class SilkVulkanMemory : IDisposable
    {
        public const ulong BlockSize = 64UL * 1024 * 1024;

        private readonly Vk _vk;
        private readonly Device _device;
        private readonly object _lock = new();
        private readonly Dictionary<(uint Type, bool Linear, bool Map), List<Block>> _pools = new();
        private bool _disposed;

        public SilkVulkanMemory(Vk vk, Device device)
        {
            _vk = vk;
            _device = device;
        }

        /// <summary>Blocks alive now (each is one vkAllocateMemory).</summary>
        public int BlockCount
        {
            get
            {
                lock (_lock)
                {
                    int count = 0;
                    foreach (List<Block> pool in _pools.Values) count += pool.Count;
                    return count;
                }
            }
        }

        public SilkVulkanAllocation Allocate(MemoryRequirements requirements, uint memoryType, bool linear, bool map)
        {
            lock (_lock)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(SilkVulkanMemory));

                ulong alignment = Math.Max(1UL, requirements.Alignment);
                ulong size = Math.Max(1UL, requirements.Size);

                if (!_pools.TryGetValue((memoryType, linear, map), out List<Block> pool))
                    _pools[(memoryType, linear, map)] = pool = new List<Block>();

                if (size <= BlockSize / 2)
                {
                    foreach (Block block in pool)
                        if (!block.Dedicated && block.TryTake(size, alignment, out ulong offset))
                            return new SilkVulkanAllocation(this, block, offset, size);
                }

                Block created;
                try { created = CreateBlock(size <= BlockSize / 2 ? BlockSize : size, memoryType, map, size > BlockSize / 2, linear); }
                catch (InvalidOperationException) when (size <= BlockSize / 2)
                {
                    // Not 64 MB left (a nearly full or small heap): this one alone, at its own size, as before pooling.
                    created = CreateBlock(size, memoryType, map, dedicated: true, linear);
                }
                pool.Add(created);
                if (!created.TryTake(size, alignment, out ulong first))
                    throw new InvalidOperationException("A new Vulkan memory block could not hold its first allocation.");
                return new SilkVulkanAllocation(this, created, first, size);
            }
        }

        internal void Free(SilkVulkanAllocation allocation)
        {
            lock (_lock)
            {
                // After the device is gone the blocks went with it; a late Dispose has nothing to give back.
                if (_disposed) return;

                Block block = allocation.Block;
                block.Give(allocation.Offset, allocation.Size);
                if (block.Used != 0) return;

                // An empty block goes back to the driver, except one spare empty shared block of its kind (so use that
                // swings around a block's edge does not allocate and free 64 MB again and again).
                List<Block> pool = _pools[(block.Type, block.Linear, block.Mapped != IntPtr.Zero)];
                int emptyShared = 0;
                foreach (Block b in pool) if (!b.Dedicated && b.Used == 0) emptyShared++;
                if (block.Dedicated || emptyShared > 1)
                {
                    pool.Remove(block);
                    DestroyBlock(block);
                }
            }
        }

        private Block CreateBlock(ulong size, uint memoryType, bool map, bool dedicated, bool linear)
        {
            MemoryAllocateInfo info = new MemoryAllocateInfo
            {
                SType = StructureType.MemoryAllocateInfo,
                AllocationSize = size,
                MemoryTypeIndex = memoryType
            };
            Result result = _vk.AllocateMemory(_device, in info, null, out DeviceMemory memory);
            if (result != Result.Success)
                throw new InvalidOperationException($"Vulkan failed to allocate memory ({size / 1024} KiB): {result}.");

            IntPtr mapped = IntPtr.Zero;
            if (map)
            {
                void* pointer = null;
                result = _vk.MapMemory(_device, memory, 0, size, 0, ref pointer);
                if (result != Result.Success)
                {
                    _vk.FreeMemory(_device, memory, null);
                    throw new InvalidOperationException($"Vulkan failed to map memory: {result}.");
                }
                mapped = (IntPtr)pointer;
            }

            return new Block(memory, size, memoryType, mapped, dedicated, linear);
        }

        private void DestroyBlock(Block block)
        {
            if (block.Mapped != IntPtr.Zero) _vk.UnmapMemory(_device, block.Memory);
            _vk.FreeMemory(_device, block.Memory, null);
        }

        /// <summary>Call after every image and buffer of the device was destroyed, before the device.</summary>
        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                foreach (List<Block> pool in _pools.Values)
                    foreach (Block block in pool)
                        DestroyBlock(block);
                _pools.Clear();
            }
        }

        internal sealed class Block
        {
            // Free ranges sorted by offset, never touching each other (merged on give).
            private readonly List<(ulong Offset, ulong Size)> _free = new();

            public Block(DeviceMemory memory, ulong size, uint type, IntPtr mapped, bool dedicated, bool linear)
            {
                Memory = memory;
                Size = size;
                Type = type;
                Mapped = mapped;
                Dedicated = dedicated;
                Linear = linear;
                _free.Add((0, size));
            }

            public DeviceMemory Memory { get; }
            public ulong Size { get; }
            public uint Type { get; }
            public IntPtr Mapped { get; }
            public bool Dedicated { get; }
            public bool Linear { get; }
            public ulong Used { get; private set; }
            public int FreeRanges => _free.Count;

            public bool TryTake(ulong size, ulong alignment, out ulong offset)
            {
                for (int i = 0; i < _free.Count; i++)
                {
                    (ulong start, ulong length) = _free[i];
                    ulong aligned = (start + alignment - 1) / alignment * alignment;
                    if (aligned + size > start + length) continue;

                    ulong before = aligned - start;
                    ulong after = start + length - (aligned + size);
                    _free.RemoveAt(i);
                    if (after > 0) _free.Insert(i, (aligned + size, after));
                    if (before > 0) _free.Insert(i, (start, before));
                    Used += size;
                    offset = aligned;
                    return true;
                }

                offset = 0;
                return false;
            }

            public void Give(ulong offset, ulong size)
            {
                int index = 0;
                while (index < _free.Count && _free[index].Offset < offset) index++;

                ulong start = offset, length = size;
                // Merge with the free range just before and just after.
                if (index > 0 && _free[index - 1].Offset + _free[index - 1].Size == start)
                {
                    start = _free[index - 1].Offset;
                    length += _free[index - 1].Size;
                    _free.RemoveAt(--index);
                }
                if (index < _free.Count && start + length == _free[index].Offset)
                {
                    length += _free[index].Size;
                    _free.RemoveAt(index);
                }
                _free.Insert(index, (start, length));
                Used -= size;
            }
        }
    }

    /// <summary>A piece of a <see cref="SilkVulkanMemory"/> block: bind at <see cref="Offset"/> of <see cref="Memory"/>.</summary>
    internal sealed class SilkVulkanAllocation
    {
        private readonly SilkVulkanMemory _owner;
        private bool _freed;

        internal SilkVulkanAllocation(SilkVulkanMemory owner, SilkVulkanMemory.Block block, ulong offset, ulong size)
        {
            _owner = owner;
            Block = block;
            Offset = offset;
            Size = size;
        }

        internal SilkVulkanMemory.Block Block { get; }
        public DeviceMemory Memory => Block.Memory;
        public ulong Offset { get; }
        public ulong Size { get; }
        /// <summary>Where this piece is in host memory (host-visible blocks only), else zero.</summary>
        public IntPtr Mapped => Block.Mapped == IntPtr.Zero ? IntPtr.Zero : Block.Mapped + (nint)Offset;

        public void Free()
        {
            if (_freed) return;
            _freed = true;
            _owner.Free(this);
        }
    }
}
