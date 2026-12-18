using Autodesk.Revit.DB;

namespace DrawingAudit.Engine
{
    internal static class RevitCompat
    {
        public static long GetIdVal(this ElementId id)
        {
            if (id == null) return -1;
#if REVIT2024_OR_GREATER
            return id.Value;
#else
            return id.IntegerValue;
#endif
        }

        public static ElementId ToElementId(long value)
        {
#if REVIT2024_OR_GREATER
            return new ElementId(value);
#else
            return new ElementId((int)value);
#endif
        }

        public static double FeetToCm(double feet)
        {
            return UnitUtils.ConvertFromInternalUnits(feet, UnitTypeId.Centimeters);
        }

        public static double FeetToMm(double feet)
        {
            return UnitUtils.ConvertFromInternalUnits(feet, UnitTypeId.Millimeters);
        }

        public static double FeetToMeters(double feet)
        {
            return UnitUtils.ConvertFromInternalUnits(feet, UnitTypeId.Meters);
        }

        public static double SqFeetToSqMeters(double sqFeet)
        {
            return UnitUtils.ConvertFromInternalUnits(sqFeet, UnitTypeId.SquareMeters);
        }
    }
}
