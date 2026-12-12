namespace Era.M1.Gc
{
    public enum ValueKind : byte
    {
        Void = 0,
        Number = 1,
        ObjectRef = 2,
        Bool = 3
    }

    public struct EraValue
    {
        public readonly ValueKind Kind;
        public readonly double NumberValue;
        public readonly int ObjectId;
        public readonly bool BoolValue;

        public EraValue(ValueKind kind, double numberValue, int objectId)
            : this(kind, numberValue, objectId, false)
        {
        }

        public EraValue(ValueKind kind, double numberValue, int objectId, bool boolValue)
        {
            Kind = kind;
            NumberValue = numberValue;
            ObjectId = objectId;
            BoolValue = boolValue;
        }

        public static EraValue Void()
        {
            return new EraValue(ValueKind.Void, 0.0, 0, false);
        }

        public static EraValue FromNumber(double value)
        {
            return new EraValue(ValueKind.Number, value, 0, false);
        }

        public static EraValue FromBool(bool value)
        {
            return new EraValue(ValueKind.Bool, 0.0, 0, value);
        }

        public static EraValue FromObject(int objectId)
        {
            return new EraValue(ValueKind.ObjectRef, 0.0, objectId, false);
        }

        public static EraValue Null()
        {
            return new EraValue(ValueKind.ObjectRef, 0.0, -1, false);
        }

        public bool IsNull
        {
            get { return Kind == ValueKind.ObjectRef && ObjectId < 0; }
        }
    }
}
