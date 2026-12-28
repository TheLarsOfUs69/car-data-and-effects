using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace User.CarDataPlugin
{
    /// <summary>
    /// What applies if a field is left empty, so that it never looks empty while the old value still applies: <c>Value</c> or, with <c>Previous</c>,
    /// the value before the input. Applied when the field or the window is left and with Enter.
    /// Number fields always have it (see NumberInput.cs): without a <c>Value</c>, an empty or invalid input restores the previous value.
    /// If the bound property is a text, its setter may handle an empty input itself (e.g. follow a default again).
    /// Otherwise its binding needs <c>UpdateSourceTrigger=Explicit</c>, so that the empty text is never applied by the binding itself.
    /// </summary>
    public static class EmptyInput
    {
        /// <summary>Text that replaces an empty input; can be bound.</summary>
        public static readonly DependencyProperty ValueProperty = DependencyProperty.RegisterAttached(
            "Value", typeof(string), typeof(EmptyInput), new PropertyMetadata(null, OnChanged));

        /// <summary>An empty input restores the previous value.</summary>
        public static readonly DependencyProperty PreviousProperty = DependencyProperty.RegisterAttached(
            "Previous", typeof(bool), typeof(EmptyInput), new PropertyMetadata(false, OnChanged));

        public static string GetValue(DependencyObject field) { return (string)field.GetValue(ValueProperty); }
        public static void SetValue(DependencyObject field, string value) { field.SetValue(ValueProperty, value); }
        public static bool GetPrevious(DependencyObject field) { return (bool)field.GetValue(PreviousProperty); }
        public static void SetPrevious(DependencyObject field, bool value) { field.SetValue(PreviousProperty, value); }

        private static void OnChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            var box = sender as TextBox;
            if (box != null) { Attach(box); }
        }

        internal static void Attach(TextBox box)
        {
            box.LostFocus -= Box_LostFocus;
            box.LostFocus += Box_LostFocus;
            box.LostKeyboardFocus -= Box_LostKeyboardFocus;
            box.LostKeyboardFocus += Box_LostKeyboardFocus;
            box.KeyDown -= Box_KeyDown;
            box.KeyDown += Box_KeyDown;
        }

        /// <summary>Applies the input of the field. What the property does not accept is replaced by its value.</summary>
        internal static void Apply(TextBox box)
        {
            var binding = box.GetBindingExpression(TextBox.TextProperty);
            if (binding == null || binding.Status == BindingStatus.Detached || !box.IsEnabled) { return; }
            if (string.IsNullOrWhiteSpace(box.Text))
            {
                if (GetPrevious(box)) { binding.UpdateTarget(); return; }
                // Keeps the binding.
                if (GetValue(box) != null) { box.SetCurrentValue(TextBox.TextProperty, GetValue(box)); }
            }
            binding.UpdateSource();
            if (binding.HasError || binding.Status == BindingStatus.UpdateSourceError) { binding.UpdateTarget(); }
        }

        private static void Box_LostFocus(object sender, RoutedEventArgs e) { Apply((TextBox)sender); }

        /// <summary>Also when changing to another window, e.g. the sim: the field keeps its focus there. Its own context menu does not count.</summary>
        private static void Box_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (!(e.NewFocus is ContextMenu) && !(e.NewFocus is MenuItem)) { Apply((TextBox)sender); }
        }

        private static void Box_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) { return; }
            var box = (TextBox)sender;
            Apply(box);
            box.SelectAll();
            e.Handled = true;
        }
    }
}
