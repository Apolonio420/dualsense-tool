using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace DualSenseTool.App;

/// <summary>(Red, Green, Blue) de un perfil -> pincel, para el punto de color de la lista.</summary>
public sealed class RgbBrushConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        byte Get(int i) => values.Length > i && values[i] is byte b ? b : (byte)0;
        return new SolidColorBrush(Color.FromRgb(Get(0), Get(1), Get(2)));
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
