// JS の Map / Set と同じ「挿入順」で列挙できるコレクション。
// シミュレーションは列挙順で乱数の消費順や浮動小数の加算順が変わるため、TS 版と同じ順序を保つ。
using System.Collections;
using System.Collections.Generic;

namespace GridCity.Sim
{
    public sealed class JsMap<TKey, TValue> : IEnumerable<KeyValuePair<TKey, TValue>> where TKey : notnull
    {
        struct Entry { public TKey Key; public TValue Value; public bool Alive; }

        readonly Dictionary<TKey, int> _index = new Dictionary<TKey, int>();
        Entry[] _entries = new Entry[8];
        int _used;
        int _iterating;

        public int Count => _index.Count;

        public bool ContainsKey(TKey key) => _index.ContainsKey(key);

        public bool TryGetValue(TKey key, out TValue value)
        {
            if (_index.TryGetValue(key, out int i)) { value = _entries[i].Value; return true; }
            value = default!;
            return false;
        }

        /// <summary>見つからなければ default（JS の get が undefined を返すのに相当）</summary>
        public TValue Get(TKey key) => _index.TryGetValue(key, out int i) ? _entries[i].Value : default!;

        public TValue this[TKey key]
        {
            get => _entries[_index[key]].Value;
            set => Set(key, value);
        }

        public void Set(TKey key, TValue value)
        {
            if (_index.TryGetValue(key, out int i)) { _entries[i].Value = value; return; }
            if (_used == _entries.Length)
            {
                if (_iterating == 0 && _index.Count < _used / 2) Compact();
                if (_used == _entries.Length) System.Array.Resize(ref _entries, _entries.Length * 2);
            }
            _entries[_used] = new Entry { Key = key, Value = value, Alive = true };
            _index[key] = _used++;
        }

        public bool Remove(TKey key)
        {
            if (!_index.TryGetValue(key, out int i)) return false;
            _index.Remove(key);
            _entries[i].Alive = false;
            _entries[i].Value = default!;
            return true;
        }

        public void Clear()
        {
            _index.Clear();
            System.Array.Clear(_entries, 0, _used);
            _used = 0;
        }

        void Compact()
        {
            int w = 0;
            for (int r = 0; r < _used; r++)
            {
                if (!_entries[r].Alive) continue;
                _entries[w] = _entries[r];
                _index[_entries[w].Key] = w;
                w++;
            }
            System.Array.Clear(_entries, w, _used - w);
            _used = w;
        }

        public IEnumerable<TValue> Values
        {
            get
            {
                _iterating++;
                try
                {
                    // JS と同じく、列挙中に追加された要素も列挙する
                    for (int i = 0; i < _used; i++) if (_entries[i].Alive) yield return _entries[i].Value;
                }
                finally { _iterating--; }
            }
        }

        public IEnumerable<TKey> Keys
        {
            get
            {
                _iterating++;
                try { for (int i = 0; i < _used; i++) if (_entries[i].Alive) yield return _entries[i].Key; }
                finally { _iterating--; }
            }
        }

        public List<TValue> ValueList()
        {
            var l = new List<TValue>(_index.Count);
            for (int i = 0; i < _used; i++) if (_entries[i].Alive) l.Add(_entries[i].Value);
            return l;
        }

        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator()
        {
            _iterating++;
            try { for (int i = 0; i < _used; i++) if (_entries[i].Alive) yield return new KeyValuePair<TKey, TValue>(_entries[i].Key, _entries[i].Value); }
            finally { _iterating--; }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public sealed class JsSet<T> : IEnumerable<T> where T : notnull
    {
        readonly JsMap<T, bool> _map = new JsMap<T, bool>();
        public JsSet() { }
        public JsSet(IEnumerable<T> items) { foreach (var x in items) Add(x); }
        public int Count => _map.Count;
        public bool Has(T v) => _map.ContainsKey(v);
        public void Add(T v) => _map.Set(v, true);
        public bool Delete(T v) => _map.Remove(v);
        public IEnumerator<T> GetEnumerator() => _map.Keys.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public static class ListExt
    {
        /// <summary>JS の Array.prototype.shift</summary>
        public static T Shift<T>(this List<T> l)
        {
            var v = l[0];
            l.RemoveAt(0);
            return v;
        }

        /// <summary>JS の Array.prototype.pop</summary>
        public static T Pop<T>(this List<T> l)
        {
            var v = l[l.Count - 1];
            l.RemoveAt(l.Count - 1);
            return v;
        }

        /// <summary>map.get(k) ?? map.set(k, []).get(k) の形</summary>
        public static List<TV> GetOrAddList<TK, TV>(this JsMap<TK, List<TV>> m, TK k) where TK : notnull
        {
            if (m.TryGetValue(k, out var l)) return l;
            l = new List<TV>();
            m.Set(k, l);
            return l;
        }
    }
}
