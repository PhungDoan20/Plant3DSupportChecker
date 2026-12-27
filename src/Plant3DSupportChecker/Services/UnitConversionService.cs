using Autodesk.AutoCAD.DatabaseServices;
using Plant3DSupportChecker.Core;

namespace Plant3DSupportChecker.Services;

public static class UnitConversionService
{
    public static DrawingLengthUnit DetectDrawingUnit(Database db)
    {
        return db.Insunits switch
        {
            UnitsValue.Millimeters => DrawingLengthUnit.Millimeters,
            UnitsValue.Centimeters => DrawingLengthUnit.Centimeters,
            UnitsValue.Meters => DrawingLengthUnit.Meters,
            UnitsValue.Inches => DrawingLengthUnit.Inches,
            UnitsValue.Feet => DrawingLengthUnit.Feet,
            _ => db.Measurement == MeasurementValue.English
                ? DrawingLengthUnit.Inches
                : DrawingLengthUnit.Millimeters
        };
    }

    public static double MmToDu(double mm, DrawingLengthUnit unit) =>
        CheckPolicy.MillimetersToDrawingUnits(mm, unit);

    public static double DuToMm(double du, DrawingLengthUnit unit) =>
        CheckPolicy.DrawingUnitsToMillimeters(du, unit);

    public static string GetUnitLabel(DrawingLengthUnit unit) => unit switch
    {
        DrawingLengthUnit.Millimeters => "mm",
        DrawingLengthUnit.Centimeters => "cm",
        DrawingLengthUnit.Meters => "m",
        DrawingLengthUnit.Inches => "in",
        DrawingLengthUnit.Feet => "ft",
        _ => "du"
    };
}
