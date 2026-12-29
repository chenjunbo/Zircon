using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;

namespace Library.Network
{
    /// <summary>A packet number this program does not know (sent by a newer program): its bytes are skipped and the connection
    /// goes on. It takes no packet number itself.</summary>
    public sealed class UnknownPacket : Packet
    {
        public short Id;
    }

    public abstract class Packet
    {
        private static readonly List<Type> Packets;
        /// <summary>Every packet type in number order (the number is its position).</summary>
        public static IReadOnlyList<Type> PacketTypes => Packets;
        private static readonly Dictionary<Type, Action<object, BinaryWriter>> TypeWrite;
        private static readonly Dictionary<Type, Func<BinaryReader, object>> TypeRead;

        public static bool IsClient { get; set; }

        public Type PacketType;

        public int Length;
        public bool ObserverPacket = true;

        static Packet()
        {
            Packets = new List<Type>();

            Type[] list = Assembly.GetExecutingAssembly().GetTypes();


            foreach (Type type in list)
            {
                if (type.BaseType != typeof(Packet) || type == typeof(UnknownPacket)) continue;
                Packets.Add(type);
            }

            Packets.Sort(ComparePackets);

            #region Writes

            TypeWrite = new Dictionary<Type, Action<object, BinaryWriter>>
            {
                [typeof(Boolean)] = (v, w) => w.Write((bool)v),
                [typeof(Byte)] = (v, w) => w.Write((Byte)v),
                [typeof(Byte[])] = (v, w) =>
                {
                    w.Write(v != null ? ((Byte[])v).Length : 0);
                    w.Write(v != null ? (Byte[])v : new byte[0]);
                },
                [typeof(Char)] = (v, w) => w.Write((Char)v),
                [typeof(Color)] = (v, w) => w.Write(((Color)v).ToArgb()),
                [typeof(DateTime)] = (v, w) => w.Write(((DateTime)v).ToBinary()),
                [typeof(Decimal)] = (v, w) => w.Write((Decimal)v),
                [typeof(Double)] = (v, w) => w.Write((Double)v),
                [typeof(Int16)] = (v, w) => w.Write((Int16)v),
                [typeof(Int32)] = (v, w) => w.Write((Int32)v),
                [typeof(Int64)] = (v, w) => w.Write((Int64)v),
                [typeof(Point)] = (v, w) =>
                {
                    w.Write(((Point)v).X);
                    w.Write(((Point)v).Y);
                },
                [typeof(SByte)] = (v, w) => w.Write((SByte)v),
                [typeof(Single)] = (v, w) => w.Write((Single)v),
                [typeof(Size)] = (v, w) =>
                {
                    w.Write(((Size)v).Width);
                    w.Write(((Size)v).Height);
                },
                [typeof(String)] = (v, w) => w.Write((String)v ?? string.Empty),
                [typeof(TimeSpan)] = (v, w) => w.Write(((TimeSpan)v).Ticks),
                [typeof(UInt16)] = (v, w) => w.Write((UInt16)v),
                [typeof(UInt32)] = (v, w) => w.Write((UInt32)v),
                [typeof(UInt64)] = (v, w) => w.Write((UInt64)v)
            };

            #endregion

            #region Reads

            TypeRead = new Dictionary<Type, Func<BinaryReader, object>>
            {
                [typeof(Boolean)] = (r) => r.ReadBoolean(),
                [typeof(Byte)] = (r) => r.ReadByte(),
                [typeof(Byte[])] = ReadByteArray,
                [typeof(Char)] = (r) => r.ReadChar(),
                [typeof(Color)] = (r) => Color.FromArgb(r.ReadInt32()),
                [typeof(DateTime)] = (r) => DateTime.FromBinary(r.ReadInt64()),
                [typeof(Decimal)] = (r) => r.ReadDecimal(),
                [typeof(Double)] = (r) => r.ReadDouble(),
                [typeof(Enum)] = (r) => r.ReadInt32(),
                [typeof(Int16)] = (r) => r.ReadInt16(),
                [typeof(Int32)] = (r) => r.ReadInt32(),
                [typeof(Int64)] = (r) => r.ReadInt64(),
                [typeof(Point)] = (r) => new Point(r.ReadInt32(), r.ReadInt32()),
                [typeof(SByte)] = (r) => r.ReadSByte(),
                [typeof(Single)] = (r) => r.ReadSingle(),
                [typeof(Size)] = (r) => new Size(r.ReadInt32(), r.ReadInt32()),
                [typeof(String)] = (r) => r.ReadString(),
                [typeof(TimeSpan)] = (r) => TimeSpan.FromTicks(r.ReadInt64()),
                [typeof(UInt16)] = (r) => r.ReadUInt16(),
                [typeof(UInt32)] = (r) => r.ReadUInt32(),
                [typeof(UInt64)] = (r) => r.ReadUInt64()
            };

            #endregion

        }

        /// <summary>
        /// The order that numbers the packets: general packets first, then by name; a client and a server packet with the
        /// same name (C.Login, S.Login) by namespace. Upstream compared only the name there, so the two counted as equal and
        /// the sort (not stable) could put them either way round: adding one packet swapped every such pair, and a client
        /// one build older than its server sent Login under the number the server reads as S.Login.
        /// </summary>
        public static int ComparePackets(Type x1, Type x2)
        {
            const string general = "Library.Network.GeneralPackets";
            bool g1 = string.Equals(x1.Namespace, general, StringComparison.Ordinal), g2 = string.Equals(x2.Namespace, general, StringComparison.Ordinal);
            if (g1 != g2) return g1 ? -1 : 1; // general packets at the top
            int byName = string.Compare(x1.Name, x2.Name, StringComparison.Ordinal);
            return byName != 0 ? byName : string.Compare(x1.Namespace, x2.Namespace, StringComparison.Ordinal);
        }

        /// <summary>Never makes room for more than there is: the count comes from the other side.</summary>
        private static object ReadByteArray(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > reader.BaseStream.Length - reader.BaseStream.Position) throw new EndOfStreamException($"{count} bytes announced");
            return reader.ReadBytes(count);
        }

        public static Packet ReceivePacket(byte[] rawBytes, out byte[] extra)
        {
            extra = rawBytes;
            Packet p = ReceivePacket(rawBytes, 0, rawBytes.Length, int.MaxValue, out int used);
            if (p == null) return null;

            extra = new byte[rawBytes.Length - used];
            Buffer.BlockCopy(rawBytes, used, extra, 0, extra.Length);
            return p;
        }

        /// <summary>The packet at <paramref name="start"/>, or null when it is not all there yet. A length no packet can have is an error, and so is a kind that <paramref name="takes"/> does not want (nothing of it is read).</summary>
        public static Packet ReceivePacket(byte[] rawBytes, int start, int count, int maxLength, out int used, Predicate<Type> takes = null)
        {
            used = 0;
            Packet p = null;

            if (count < 4) return null; //4Bytes: Packet Size |

            int length = rawBytes[start + 3] << 24 | rawBytes[start + 2] << 16 | rawBytes[start + 1] << 8 | rawBytes[start];

            if (length < 6 || length > maxLength) throw new InvalidDataException($"A packet of {length} bytes");
            if (length > count) return null;
            used = length;

            // Only this packet's bytes: a packet from a newer or older program with fewer fields stops at its end (below).
            using (MemoryStream stream = new MemoryStream(rawBytes, start, length))
            using (BinaryReader reader = new BinaryReader(stream))
            {
                stream.Seek(4, SeekOrigin.Begin);

                short id = reader.ReadInt16();
                if (id >= 0 && id < Packets.Count)
                {
                    if (takes != null && !takes(Packets[id])) throw new InvalidDataException("no handler for " + Packets[id].FullName);
                    p = (Packet)Activator.CreateInstance(Packets[id]);
                    p.PacketType = Packets[id];
                    ReadObject(reader, p);
                }
                else
                    p = new UnknownPacket { PacketType = typeof(UnknownPacket), Id = id }; // P6-1: from a newer program; skipped, not a disconnect
            }

            p.Length = length;

            return p;
        }
        public byte[] GetPacketBytes()
        {
            byte[] packet;

            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write((short)Packets.IndexOf(GetType()));
                WriteObject(writer, this);
                packet = stream.ToArray();
            }

            Length = packet.Length;

            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(packet.Length + 4); //| 4Bytes: Packet Size | Data... |
                writer.Write(packet);

                return stream.ToArray();
            }
        }

        private static void WriteObject(BinaryWriter writer, object ob)
        {
            PropertyInfo[] properties = ob.GetType().GetProperties();

            foreach (PropertyInfo item in properties)
            {
                if (item.GetCustomAttribute<IgnorePropertyPacket>() != null) continue;

                Action<object, BinaryWriter> writeAction;
                if (!TypeWrite.TryGetValue(item.PropertyType, out writeAction))
                {

                    if (item.PropertyType.IsClass)
                    {
                        object value = item.GetValue(ob);
                        writer.Write(value != null);
                        if (value == null) continue;
                    }

                    if (item.PropertyType.IsEnum)
                        TypeWrite[item.PropertyType.GetEnumUnderlyingType()](item.GetValue(ob), writer);
                    else if (item.PropertyType.IsGenericType)
                    {
                        if (item.PropertyType.GetGenericTypeDefinition() == typeof(List<>))
                        {
                            IList list = (IList)item.GetValue(ob);

                            writer.Write(list.Count);
                            Type genType = item.PropertyType.GetGenericArguments()[0];

                            if (!TypeWrite.TryGetValue(genType, out writeAction))
                            {
                                if (genType.IsEnum)
                                {
                                    genType = genType.GetEnumUnderlyingType();
                                    foreach (object x in list)
                                        TypeWrite[genType](x, writer);
                                }
                                else
                                {
                                    foreach (object x in list)
                                    {
                                        writer.Write(x != null);

                                        if (x == null) continue;

                                        WriteObject(writer, x);
                                    }
                                }
                            }
                            else
                            {
                                foreach (object x in list)
                                    writeAction(x, writer);
                            }
                        }
                        else if (item.PropertyType.GetGenericTypeDefinition() == typeof(SortedDictionary<,>) || item.PropertyType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
                        {
                            IDictionary dictionary = (IDictionary)item.GetValue(ob);

                            writer.Write(dictionary.Count);

                            Type genKey = item.PropertyType.GetGenericArguments()[0];
                            Type genValue = item.PropertyType.GetGenericArguments()[1];

                            Action<object, BinaryWriter> keyAction = null;
                            Action<object, BinaryWriter> valueAction = null;


                            if (!TypeWrite.TryGetValue(genKey, out keyAction))
                            {
                                if (genKey.IsEnum)
                                    keyAction = TypeWrite[genKey.GetEnumUnderlyingType()];
                            }

                            if (!TypeWrite.TryGetValue(genValue, out valueAction))
                            {
                                if (genValue.IsEnum)
                                    valueAction = TypeWrite[genValue.GetEnumUnderlyingType()];
                            }

                            foreach (object key in dictionary.Keys)
                            {
                                if (keyAction == null)
                                    WriteObject(writer, key); //Not allowed to have Null Key so no point checking.
                                else
                                    keyAction(key, writer);

                                if (valueAction == null)
                                {
                                    writer.Write(dictionary[key] != null);
                                    if (dictionary[key] == null) continue;

                                    WriteObject(writer, dictionary[key]);
                                }
                                else
                                    valueAction(dictionary[key], writer);
                            }
                        }
                    }
                    else if (item.PropertyType.IsClass)
                        WriteObject(writer, item.GetValue(ob));
                    else
                        throw new NotImplementedException($"Not Implemented Exception: WirteObject: Type:{item.PropertyType}.");

                    continue;
                }

                writeAction(item.GetValue(ob), writer);
            }
        }
        private const int MaxDepth = 32;
        private static void ReadObject(BinaryReader reader, object ob, int depth = 0)
        {
            // An item can hold gems, which are items: made-up packets nest them until the stack is full, and that ends the program.
            if (depth > MaxDepth) throw new InvalidDataException("A packet nested too deep");

            Type type = ob.GetType();
            PropertyInfo[] properties = type.GetProperties();

            foreach (PropertyInfo item in properties)
            {
                if (item.GetCustomAttribute<IgnorePropertyPacket>() != null) continue;
                // P2-16: a packet written before a field was added ends early; the missing fields keep their defaults.
                // Texts stay null then: that is how an older client is told apart. A made-up short packet only costs its sender
                // the connection (BaseConnection.PacketFailed).
                if (reader.BaseStream.Position >= reader.BaseStream.Length) break;

                Func<BinaryReader, object> readAction;
                if (!TypeRead.TryGetValue(item.PropertyType, out readAction))
                {
                    if (item.PropertyType.IsClass)
                    {
                        if (!reader.ReadBoolean()) continue;
                        item.SetValue(ob, Activator.CreateInstance(item.PropertyType));
                    }

                    if (item.PropertyType.IsEnum)
                        item.SetValue(ob, TypeRead[item.PropertyType.GetEnumUnderlyingType()](reader));
                    else if (item.PropertyType.IsGenericType)
                    {
                        if (item.PropertyType.GetGenericTypeDefinition() == typeof(List<>))
                        {
                            IList list = (IList)item.GetValue(ob);

                            int count = reader.ReadInt32();
                            Type genType = item.PropertyType.GetGenericArguments()[0];
                            if (!TypeRead.TryGetValue(genType, out readAction))
                            {
                                if (genType.IsEnum)
                                {
                                    genType = genType.GetEnumUnderlyingType();

                                    for (int i = 0; i < count; i++)
                                        list.Add(TypeRead[genType](reader));
                                }
                                else
                                {
                                    for (int i = 0; i < count; i++)
                                    {
                                        if (!reader.ReadBoolean()) continue;

                                        object value = Activator.CreateInstance(genType);
                                        list.Add(value);
                                        ReadObject(reader, value, depth + 1);
                                    }
                                }
                            }
                            else
                            {
                                for (int i = 0; i < count; i++)
                                    list.Add(readAction(reader));
                            }
                        }
                        else if (item.PropertyType.GetGenericTypeDefinition() == typeof(SortedDictionary<,>) || item.PropertyType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
                        {
                            IDictionary dictionary = (IDictionary)item.GetValue(ob);

                            int count = reader.ReadInt32();

                            Type genKey = item.PropertyType.GetGenericArguments()[0];
                            Type genValue = item.PropertyType.GetGenericArguments()[1];

                            Func<BinaryReader, object> keyAction = null;
                            Func<BinaryReader, object> valueAction = null;

                            if (!TypeRead.TryGetValue(genKey, out keyAction))
                            {
                                if (genKey.IsEnum)
                                    keyAction = TypeRead[genKey.GetEnumUnderlyingType()];
                            }

                            if (!TypeRead.TryGetValue(genValue, out valueAction))
                            {
                                if (genValue.IsEnum)
                                    valueAction = TypeRead[genValue.GetEnumUnderlyingType()];
                            }

                            for (int i = 0; i < count; i++)
                            {
                                object key;
                                object value;

                                if (keyAction == null)
                                {
                                    key = Activator.CreateInstance(genKey); //Never Null as it's a key

                                    ReadObject(reader, key, depth + 1);
                                }
                                else
                                    key = keyAction(reader);

                                if (valueAction == null)
                                {
                                    if (!reader.ReadBoolean())
                                    {
                                        value = null;
                                    }
                                    else
                                    {
                                        value = Activator.CreateInstance(genValue);

                                        ReadObject(reader, value, depth + 1);
                                    }
                                }
                                else
                                    value = valueAction(reader);

                                dictionary[key] = value;
                            }
                        }
                    }
                    else if (item.PropertyType.IsClass)
                        ReadObject(reader, item.GetValue(ob), depth + 1);
                    else
                        throw new NotImplementedException($"Not Implemented Exception: ReadObject: Type: {item.PropertyType}.");

                    continue;
                }

                item.SetValue(ob, readAction(reader));
            }

            MethodInfo[] Methods = type.GetMethods();

            foreach (MethodInfo item in Methods)
            {
                if (item.GetCustomAttribute<CompleteObject>() == null) continue;

                item.Invoke(ob, null);
            }
        }
    }

    [AttributeUsage(AttributeTargets.Property)]
    internal class IgnorePropertyPacket : Attribute
    {

    }

    [AttributeUsage(AttributeTargets.Method)]
    internal class CompleteObject : Attribute
    {

    }
}
