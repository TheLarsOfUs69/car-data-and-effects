using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace User.CarDataPlugin
{
    /// <summary>
    /// Contains the titles and rows of a table. Below <see cref="MinTableWidth"/>, the table keeps this width and can be scrolled sideways with a
    /// bar at its bottom or with Shift and the mouse wheel. While the end of the table is below the visible part of the page, the bar is at the
    /// bottom of this part instead, so that hidden columns are always noticed.
    /// </summary>
    public sealed class WideTable : ScrollViewer
    {
        /// <summary>Distance of the bar to the bottom of the page.</summary>
        private const double Gap = 4;
        /// <summary>The titles and the first row are never covered.</summary>
        private const double Top = 64;

        public static readonly DependencyProperty MinTableWidthProperty = DependencyProperty.Register(nameof(MinTableWidth), typeof(double), typeof(WideTable),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

        private readonly TranslateTransform _shift = new TranslateTransform();
        private FrameworkElement _bar;
        private UIElement _back;
        private ScrollViewer _page;

        public WideTable()
        {
            Loaded += delegate
            {
                _page = FindPage();
                LayoutUpdated -= PlaceBar;
                LayoutUpdated += PlaceBar;
            };
            Unloaded += delegate { LayoutUpdated -= PlaceBar; };
        }

        /// <summary>Sum of the fixed and minimum widths of all columns, including the margin of the rows (12).</summary>
        public double MinTableWidth
        {
            get { return (double)GetValue(MinTableWidthProperty); }
            set { SetValue(MinTableWidthProperty, value); }
        }

        /// <summary>How far the bar is above the end of the table.</summary>
        internal double BarShift { get { return -_shift.Y; } }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            _bar = GetTemplateChild("PART_Bar") as FrameworkElement;
            _back = GetTemplateChild("PART_Back") as UIElement;
            if (_bar != null) { _bar.RenderTransform = _shift; }
        }

        protected override Size MeasureOverride(Size constraint)
        {
            var table = Content as FrameworkElement;
            if (table != null)
            {
                var tooNarrow = !double.IsInfinity(constraint.Width) && constraint.Width < MinTableWidth;
                table.Width = tooNarrow ? MinTableWidth : double.NaN;
                HorizontalScrollBarVisibility = tooNarrow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            }
            return base.MeasureOverride(constraint);
        }

        protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
        {
            base.OnPreviewMouseWheel(e);
            var source = e.OriginalSource as Visual;
            // The list of an open drop-down field is not part of the table
            if (e.Handled || Keyboard.Modifiers != ModifierKeys.Shift || ScrollableWidth <= 0 || source == null || !IsAncestorOf(source)) { return; }
            ScrollToHorizontalOffset(HorizontalOffset - e.Delta / 2.0);
            e.Handled = true;
        }

        /// <summary>The normal wheel and the keys belong to the page; without this, they would end here.</summary>
        protected override void OnMouseWheel(MouseWheelEventArgs e) { }
        protected override void OnKeyDown(KeyEventArgs e) { }

        private ScrollViewer FindPage()
        {
            for (var parent = VisualTreeHelper.GetParent(this); parent != null; parent = VisualTreeHelper.GetParent(parent))
            {
                if (parent is ScrollViewer) { return (ScrollViewer)parent; }
            }
            return null;
        }

        private void PlaceBar(object sender, EventArgs e)
        {
            var shift = 0.0;
            if (_bar != null && _page != null && IsVisible && _bar.IsVisible && _page.IsAncestorOf(this))
            {
                var below = TranslatePoint(new Point(0, ActualHeight), _page).Y - (_page.ViewportHeight - Gap);
                shift = Math.Max(0, Math.Min(below, ActualHeight - _bar.ActualHeight - Top));
            }
            if (Math.Abs(shift + _shift.Y) < 0.5) { return; }
            _shift.Y = -shift;
            if (_back != null) { _back.Opacity = shift > 0 ? 0.92 : 0; }
        }
    }
}
