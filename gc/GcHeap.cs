using System;
using System.Collections.Generic;

namespace Era.M1.Gc
{
    public delegate void RootVisitor(EraValue value);
    public delegate void RootScanner(RootVisitor visit);

    public abstract class HeapObject
    {
        internal bool Marked;

        internal virtual void TraceChildren(Action<int> markObjectId)
        {
        }

        protected static void MarkValueIfRef(EraValue value, Action<int> markObjectId)
        {
            if (value.Kind == ValueKind.ObjectRef && value.ObjectId >= 0)
            {
                markObjectId(value.ObjectId);
            }
        }
    }

    public sealed class EraStringObj : HeapObject
    {
        public readonly string Value;

        public EraStringObj(string value)
        {
            Value = value ?? string.Empty;
        }
    }

    public sealed class EraListObj : HeapObject
    {
        public readonly ValueKind ElementKind;
        public readonly List<EraValue> Items;

        public EraListObj()
            : this(ValueKind.Void, 0)
        {
        }

        public EraListObj(ValueKind elementKind)
            : this(elementKind, 0)
        {
        }

        public EraListObj(int initialCapacity)
            : this(ValueKind.Void, initialCapacity)
        {
        }

        public EraListObj(ValueKind elementKind, int initialCapacity)
        {
            ElementKind = elementKind;
            Items = new List<EraValue>(Math.Max(0, initialCapacity));
        }

        internal override void TraceChildren(Action<int> markObjectId)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                MarkValueIfRef(Items[i], markObjectId);
            }
        }
    }

    public sealed class EraInstanceObj : HeapObject
    {
        public readonly int TypeId;
        public readonly EraValue[] Fields;

        public EraInstanceObj(int typeId, int fieldCount)
        {
            TypeId = typeId;
            Fields = new EraValue[Math.Max(0, fieldCount)];
        }

        internal override void TraceChildren(Action<int> markObjectId)
        {
            for (int i = 0; i < Fields.Length; i++)
            {
                MarkValueIfRef(Fields[i], markObjectId);
            }
        }
    }

    public sealed class EraClosureObj : HeapObject
    {
        public readonly int FuncIndex;
        public readonly EraValue[] Captures;

        public EraClosureObj(int funcIndex, EraValue[] captures)
        {
            FuncIndex = funcIndex;
            Captures = captures ?? new EraValue[0];
        }

        internal override void TraceChildren(Action<int> markObjectId)
        {
            for (int i = 0; i < Captures.Length; i++)
            {
                MarkValueIfRef(Captures[i], markObjectId);
            }
        }
    }

    internal sealed class LegacyOpaqueObj : HeapObject
    {
        public readonly object Inner;

        public LegacyOpaqueObj(object inner)
        {
            Inner = inner;
        }
    }

    /// <summary>
    /// Slotted managed heap with iterative BFS Mark-and-Sweep garbage collection
    /// and free-slot reuse for reclaimed object IDs.
    /// </summary>
    public sealed class GcHeap
    {
        public const int DefaultCollectionThreshold = 256;

        private readonly List<HeapObject> _slots;
        private readonly Stack<int> _freeSlots;
        private readonly int _minThreshold;
        private int _threshold;

        public GcHeap()
            : this(DefaultCollectionThreshold)
        {
        }

        public GcHeap(int initialThreshold)
        {
            if (initialThreshold < 1)
            {
                throw new ArgumentOutOfRangeException("initialThreshold", "GC collection threshold must be at least 1.");
            }
            _slots = new List<HeapObject>();
            _freeSlots = new Stack<int>();
            _minThreshold = initialThreshold;
            _threshold = initialThreshold;
        }

        public int ObjectCount
        {
            get { return _slots.Count; }
        }

        public int LiveObjectCount { get; private set; }
        public int FreeSlotCount { get { return _freeSlots.Count; } }
        public int CollectionThreshold { get { return _threshold; } }
        public long TotalAllocated { get; private set; }
        public long TotalCollections { get; private set; }
        public long TotalFreed { get; private set; }

        public int Allocate(object obj)
        {
            HeapObject managed = obj as HeapObject ?? new LegacyOpaqueObj(obj);
            return AllocateManaged(managed, null);
        }

        public int AllocateManaged(HeapObject obj, RootScanner scanner)
        {
            if (obj == null)
            {
                throw new ArgumentNullException("obj");
            }

            if (scanner != null && LiveObjectCount >= _threshold)
            {
                Collect(scanner);
            }

            int slotId;
            if (_freeSlots.Count > 0)
            {
                slotId = _freeSlots.Pop();
                _slots[slotId] = obj;
            }
            else
            {
                slotId = _slots.Count;
                _slots.Add(obj);
            }

            LiveObjectCount++;
            TotalAllocated++;
            return slotId;
        }

        public int AllocateString(string value, RootScanner scanner)
        {
            return AllocateManaged(new EraStringObj(value), scanner);
        }

        public int AllocateList(RootScanner scanner)
        {
            return AllocateManaged(new EraListObj(), scanner);
        }

        public int AllocateInstance(int typeId, int fieldCount, RootScanner scanner)
        {
            return AllocateManaged(new EraInstanceObj(typeId, fieldCount), scanner);
        }

        public object GetObject(int objectId)
        {
            if (objectId < 0 || objectId >= _slots.Count || _slots[objectId] == null)
            {
                throw new ArgumentOutOfRangeException("objectId");
            }
            HeapObject entry = _slots[objectId];
            LegacyOpaqueObj opaque = entry as LegacyOpaqueObj;
            return opaque != null ? opaque.Inner : entry;
        }

        public bool TryGetManaged<T>(int objectId, out T obj) where T : HeapObject
        {
            if (objectId >= 0 && objectId < _slots.Count)
            {
                obj = _slots[objectId] as T;
                return obj != null;
            }
            obj = null;
            return false;
        }

        public void Collect(IEnumerable<EraValue> roots)
        {
            if (roots == null)
            {
                Collect((RootScanner)null);
                return;
            }

            Collect(delegate(RootVisitor visit)
            {
                foreach (EraValue root in roots)
                {
                    visit(root);
                }
            });
        }

        public void Collect(RootScanner scanner)
        {
            TotalCollections++;

            var markQueue = new Queue<int>();
            Action<int> markObjectId = delegate(int objectId)
            {
                if (objectId >= 0 && objectId < _slots.Count)
                {
                    HeapObject entry = _slots[objectId];
                    if (entry != null && !entry.Marked)
                    {
                        entry.Marked = true;
                        markQueue.Enqueue(objectId);
                    }
                }
            };

            if (scanner != null)
            {
                scanner(delegate(EraValue root)
                {
                    if (root.Kind == ValueKind.ObjectRef && root.ObjectId >= 0)
                    {
                        markObjectId(root.ObjectId);
                    }
                });
            }

            while (markQueue.Count > 0)
            {
                int currentId = markQueue.Dequeue();
                HeapObject currentObj = _slots[currentId];
                if (currentObj != null)
                {
                    currentObj.TraceChildren(markObjectId);
                }
            }

            Sweep();
        }

        private void Sweep()
        {
            for (int id = 0; id < _slots.Count; id++)
            {
                HeapObject entry = _slots[id];
                if (entry == null)
                {
                    continue;
                }

                if (entry.Marked)
                {
                    entry.Marked = false;
                }
                else
                {
                    _slots[id] = null;
                    _freeSlots.Push(id);
                    LiveObjectCount--;
                    TotalFreed++;
                }
            }

            int nextThreshold = LiveObjectCount * 2;
            if (nextThreshold < LiveObjectCount + 32)
            {
                nextThreshold = LiveObjectCount + 32;
            }
            _threshold = Math.Max(_minThreshold, nextThreshold);
        }
    }
}
