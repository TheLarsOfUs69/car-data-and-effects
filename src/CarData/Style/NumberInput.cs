using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace User.CarDataPlugin
{
    /// <summary>
    /// Keyboard of number fields: arrow up/down changes the value by <c>Step</c> and applies it immediately, Enter applies the input.
    /// A held key keeps counting, with the delay and the speed of the keyboard settings of Windows.
    /// The limits of a value belong to its property, which corrects the text through the binding.
    /// An empty or invalid input never remains in the field, see EmptyInput.cs.
    /// </summary>
    public static class NumberInput
    {
        /// <summary>Step of the arrow keys; 0 = no number field.</summary>
        public static readonly DependencyProperty StepProperty = DependencyProperty.RegisterAttached(
            "Step", typeof(double), typeof(NumberInput), new PropertyMetadata(0.0, OnStepChanged));

        /// <summary>The arrow keys do not go below this value; only needed if a smaller value has a special meaning.</summary>
        public static readonly DependencyProperty MinimumProperty = DependencyProperty.RegisterAttached(
            "Minimum", typeof(double), typeof(NumberInput), new PropertyMetadata(double.NegativeInfinity));

        public static double GetStep(DependencyObject field) { return (double)field.GetValue(StepProperty); }
        public static void SetStep(DependencyObject field, double value) { field.SetValue(StepProperty, value); }
        public static double GetMinimum(DependencyObject field) { return (double)field.GetValue(MinimumProperty); }
        public static void SetMinimum(DependencyObject field, double value) { field.SetValue(MinimumProperty, value); }

        private static void OnStepChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            var box = sender as TextBox;
            if (box == null) { return; }
            box.PreviewKeyDown -= Box_PreviewKeyDown;
            if ((double)e.NewValue == 0) { return; }
            box.PreviewKeyDown += Box_PreviewKeyDown;
            EmptyInput.Attach(box);
        }

        private static void Box_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var box = (TextBox)sender;
            if (e.Key == Key.Up || e.Key == Key.Down)
            {
                double value;
                if (!double.TryParse(box.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) { return; }
                var next = e.Key == Key.Up ? value + GetStep(box) : Math.Min(value, Math.Max(GetMinimum(box), value - GetStep(box)));
                // Keeps the binding.
                box.SetCurrentValue(TextBox.TextProperty, next.ToString("0.##", CultureInfo.InvariantCulture));
            }
            else if (e.Key != Key.Enter) { return; }

            EmptyInput.Apply(box);
            box.SelectAll();
            e.Handled = true;
        }
    }
}
