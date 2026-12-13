using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace SqlRowRecover.Extension.UI.Converters
{
    /// <summary>
    /// Converts operation type strings to color brushes for the results grid.
    /// </summary>
    public class OperationToColorConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string operation = value?.ToString() ?? "";

            return operation switch
            {
                "Insert" => new SolidColorBrush(Color.FromRgb(78, 201, 176)),    // Teal
                "Delete" => new SolidColorBrush(Color.FromRgb(244, 71, 71)),     // Red
                "ModifyRow" => new SolidColorBrush(Color.FromRgb(220, 220, 170)), // Yellow
                "ModifyColumns" => new SolidColorBrush(Color.FromRgb(206, 145, 120)), // Orange
                _ => new SolidColorBrush(Color.FromRgb(241, 241, 241))           // White
            };
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
