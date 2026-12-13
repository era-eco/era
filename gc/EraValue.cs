namespace Era.M1.Gc
{
    public enum ValueKind : byte
    {
        Void = 0,
        Number = 1,
        ObjectRef = 2,
        Bool = 3,
        Int32 = 4,
        Int64 = 5,
        Float32 = 6
    }

    public struct EraValue
    {
        public readonly ValueKind Kind;
        public readonly double NumberValue;
        public readonly int ObjectId;
        public readonly bool BoolValue;
        public readonly long Int64Value;
        public readonly float Float32Value;

        public int Int32Value
        {
            get { return unchecked((int)Int64Value); }
        }

        public EraValue(ValueKind kind, double numberValue, int objectId)
            : this(kind, numberValue, objectId, false, 0L, 0.0f)
        {
        }

        public EraValue(ValueKind kind, double numberValue, int objectId, bool boolValue)
            : this(kind, numberValue, objectId, boolValue, 0L, 0.0f)
        {
        }

        public EraValue(ValueKind kind, double numberValue, int objectId, bool boolValue, long int64Value, float float32Value)
        {
            Kind = kind;
            NumberValue = numberValue;
            ObjectId = objectId;
            BoolValue = boolValue;
            Int64Value = int64Value;
            Float32Value = float32Value;
        }

        public static EraValue Void()
        {
            return new EraValue(ValueKind.Void, 0.0, 0, false, 0L, 0.0f);
        }

        public static EraValue FromNumber(double value)
        {
            return new EraValue(ValueKind.Number, value, 0, false, 0L, 0.0f);
        }

        public static EraValue FromBool(bool value)
        {
            return new EraValue(ValueKind.Bool, 0.0, 0, value, 0L, 0.0f);
        }

        public static EraValue FromObject(int objectId)
        {
            return new EraValue(ValueKind.ObjectRef, 0.0, objectId, false, 0L, 0.0f);
        }

        public static EraValue Null()
        {
            return new EraValue(ValueKind.ObjectRef, 0.0, -1, false, 0L, 0.0f);
        }

        public static EraValue FromInt32(int value)
        {
            return new EraValue(ValueKind.Int32, 0.0, 0, false, (long)value, 0.0f);
        }

        public static EraValue FromInt64(long value)
        {
            return new EraValue(ValueKind.Int64, 0.0, 0, false, value, 0.0f);
        }

        public static EraValue FromFloat32(float value)
        {
            return new EraValue(ValueKind.Float32, 0.0, 0, false, 0L, value);
        }

        public bool IsNull
        {
            get { return Kind == ValueKind.ObjectRef && ObjectId < 0; }
        }
    }
}
