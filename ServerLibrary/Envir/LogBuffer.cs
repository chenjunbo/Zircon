using System;
using System.Collections.Generic;

namespace Server.Envir
{
    public readonly record struct LogEntry(long Seq, DateTime Time, string Text);

    /// <summary>
    /// Bounded in-memory log with increasing sequence numbers, so any number of readers (web admin
    /// pages) can poll "everything after N" without consuming entries from each other.
    /// Thread-safe; writers never block on readers for more than a copy of the requested slice.
    /// </summary>
    public sealed class LogBuffer
    {
        private readonly LogEntry[] _items;
        private readonly object _gate = new object();
        private long _nextSeq = 1;   // sequence of the next entry to add
        private int _count;

        public LogBuffer(int capacity)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            _items = new LogEntry[capacity];
        }

        public int Capacity => _items.Length;

        /// <summary>Sequence of the newest entry (0 when empty).</summary>
        public long LastSeq { get { lock (_gate) return _nextSeq - 1; } }

        public long Add(DateTime time, string text)
        {
            lock (_gate)
            {
                long seq = _nextSeq++;
                _items[(int)(seq % _items.Length)] = new LogEntry(seq, time, text ?? string.Empty);
                if (_count < _items.Length) _count++;
                return seq;
            }
        }

        /// <summary>
        /// Entries with Seq &gt; <paramref name="after"/>, oldest first, at most <paramref name="limit"/>.
        /// With after &lt; 0 the newest <paramref name="limit"/> entries are returned.
        /// <paramref name="missed"/> counts entries after <paramref name="after"/> that were already overwritten.
        /// </summary>
        public List<LogEntry> Read(long after, int limit, out long lastSeq, out long missed)
        {
            limit = Math.Clamp(limit, 1, _items.Length);
            var result = new List<LogEntry>();

            lock (_gate)
            {
                lastSeq = _nextSeq - 1;
                long oldest = _nextSeq - _count; // sequence of the oldest retained entry

                long from;
                if (after < 0)
                    from = Math.Max(oldest, lastSeq - limit + 1);
                else
                    from = Math.Max(oldest, after + 1);

                missed = after >= 0 && after + 1 < oldest ? oldest - (after + 1) : 0;

                for (long seq = from; seq <= lastSeq && result.Count < limit; seq++)
                    result.Add(_items[(int)(seq % _items.Length)]);
            }

            return result;
        }

    }
}
