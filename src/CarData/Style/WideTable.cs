using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace User.CarDataPlugin
{
    /// <summary>
    /// Contains the titles and rows of a table, each in a <see cref="TableCells"/>. A column is never narrower than its longest entry or its
    /// title. If the page is too narrow for all columns, the table is scrolled sideways with the bar of the page (<see cref="SideBar"/>) or with
    /// Shift and the mouse wheel. One table per page.
    /// </summary>
    public sealed class WideTable : ScrollViewer
    {
        /// <summary>Margin of the cells within a row, left and right together.</summary>
        private const double RowMargin = 12;

        public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(nameof(Columns), typeof(string), typeof(WideTable),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure, (d, e) => ((WideTable)d).ReadColumns((string)e.NewValue)));

        private readonly List<TableCells> _rows = new List<TableCells>();
        private double[] _minimum = new double[0], _share = new double[0];
        private bool _isMeasuring, _hasNews;
        private SideBar _bar;

        public WideTable()
        {
            Loaded += delegate { FindBar(); UpdateBar(); };
        }

        /// <summary>One entry per column, separated by commas: the minimum width, and with "*" the share of the remaining space ("*" alone is 1), e.g. "120*3,150*4,170".</summary>
        public string Columns
        {
            get { return (string)GetValue(ColumnsProperty); }
            set { SetValue(ColumnsProperty, value); }
        }

        /// <summary>Current widths of the columns.</summary>
        internal double[] Widths { get; private set; } = new double[0];

        private void ReadColumns(string text)
        {
            var parts = text.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('*')).ToList();
            _minimum = parts.Select(p => double.Parse(p[0], CultureInfo.InvariantCulture)).ToArray();
            _share = parts.Select(p => p.Length < 2 ? 0 : p[1] == "" ? 1 : double.Parse(p[1], CultureInfo.InvariantCulture)).ToArray();
            Widths = _minimum;
        }

        /// <summary>Shares the width between the columns with a share, but none gets less than it needs.</summary>
        internal static double[] Distribute(double[] needed, double[] share, double width)
        {
            var widths = (double[])needed.Clone();
            var open = Enumerable.Range(0, needed.Length).Where(i => share[i] > 0).ToList();
            var rest = width - needed.Where((n, i) => share[i] <= 0).Sum();
            while (open.Count > 0)
            {
                var unit = rest / open.Sum(i => share[i]);
                var full = open.Where(i => needed[i] > unit * share[i]).ToList();
                if (full.Count == 0)
                {
                    foreach (var i in open) { widths[i] = unit * share[i]; }
                    break;
                }
                foreach (var i in full) { rest -= needed[i]; open.Remove(i); }
            }
            return widths;
        }

        internal void Add(TableCells row)
        {
            if (!_rows.Contains(row)) { _rows.Add(row); }
        }

        /// <summary>A row needs other widths than before.</summary>
        internal void Refresh()
        {
            _hasNews = true;
            if (!_isMeasuring) { InvalidateMeasure(); }
        }

        protected override Size MeasureOverride(Size constraint)
        {
            _isMeasuring = true;
            try
            {
                var size = new Size();
                // New rows are only known after the first pass
                for (var pass = 0; pass < 3; pass++)
                {
                    _hasNews = false;
                    SetWidths(constraint.Width);
                    size = base.MeasureOverride(constraint);
                    if (!_hasNews) { break; }
                }
                return size;
            }
            finally { _isMeasuring = false; }
        }

        private void SetWidths(double available)
        {
            // Deleted rows are no longer connected with the table
            _rows.RemoveAll(r => !IsAncestorOf(r));
            var needed = _minimum.Select((m, i) => Math.Max(m, _rows.Count == 0 ? 0 : _rows.Max(r => r.GetNeeded(i)))).ToArray();
            var total = needed.Sum() + RowMargin;
            var tooNarrow = double.IsInfinity(available) || available < total;
            var table = Content as FrameworkElement;
            if (table != null) { table.Width = tooNarrow ? total : double.NaN; }
            HorizontalScrollBarVisibility = tooNarrow ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;

            var widths = tooNarrow ? needed : Distribute(needed, _share, available - RowMargin);
            if (widths.SequenceEqual(Widths)) { return; }
            Widths = widths;
            foreach (var row in _rows) { row.InvalidateMeasure(); row.InvalidateArrange(); }
        }

        // ---------- Scrolling ----------

        private void FindBar()
        {
            for (var parent = VisualTreeHelper.GetParent(this); parent != null; parent = VisualTreeHelper.GetParent(parent))
            {
                var page = parent as ScrollViewer;
                if (page == null || page.Template == null) { continue; }
                _bar = page.Template.FindName("PART_SideBar", page) as SideBar;
                return;
            }
        }

        private void UpdateBar()
        {
            if (_bar != null && IsLoaded) { _bar.Show(this); }
        }

        protected override void OnScrollChanged(ScrollChangedEventArgs e)
        {
            base.OnScrollChanged(e);
            UpdateBar();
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
    }

    /// <summary>
    /// Titles or fields of one row of a <see cref="WideTable"/>, placed with Grid.Column. A field over several columns (Grid.ColumnSpan) has no
    /// influence on their widths.
    /// </summary>
    public sealed class TableCells : Panel
    {
        /// <summary>Width of the button "Remove" beside the last field. It is always reserved, so that no column changes when the button appears.</summary>
        private const double RemoveWidth = 30;

        private double[] _needed = new double[0];
        private WideTable _table;

        internal double GetNeeded(int column) { return column < _needed.Length ? _needed[column] : 0; }

        private WideTable FindTable()
        {
            for (var parent = VisualTreeHelper.GetParent(this); parent != null; parent = VisualTreeHelper.GetParent(parent))
            {
                if (parent is WideTable) { return (WideTable)parent; }
            }
            return null;
        }

        private static double GetNeeded(UIElement child)
        {
            var field = child as DockPanel;
            if (field == null || field.Visibility == Visibility.Collapsed || field.Children.Count < 2) { return child.DesiredSize.Width; }
            return field.Children[field.Children.Count - 1].DesiredSize.Width + RemoveWidth;
        }

        protected override Size MeasureOverride(Size available)
        {
            if (_table == null) { _table = FindTable(); }
            if (_table == null) { return new Size(); }
            var widths = _table.Widths;
            var needed = new double[widths.Length];
            var height = 0.0;
            foreach (UIElement child in InternalChildren)
            {
                var column = Grid.GetColumn(child);
                var span = Grid.GetColumnSpan(child);
                // Without a limit, so that a longer text is noticed immediately
                child.Measure(new Size(span > 1 ? widths.Skip(column).Take(span).Sum() : double.PositiveInfinity, available.Height));
                if (span == 1 && column < needed.Length) { needed[column] = Math.Max(needed[column], Math.Ceiling(GetNeeded(child))); }
                height = Math.Max(height, child.DesiredSize.Height);
            }
            _table.Add(this);
            if (!needed.SequenceEqual(_needed))
            {
                _needed = needed;
                _table.Refresh();
            }
            return new Size(widths.Sum(), height);
        }

        protected override Size ArrangeOverride(Size final)
        {
            if (_table == null) { return final; }
            var widths = _table.Widths;
            foreach (UIElement child in InternalChildren)
            {
                var column = Grid.GetColumn(child);
                child.Arrange(new Rect(widths.Take(column).Sum(), 0, widths.Skip(column).Take(Grid.GetColumnSpan(child)).Sum(), final.Height));
            }
            return final;
        }
    }

    /// <summary>Horizontal scroll bar of a page (style Page) for its <see cref="WideTable"/>; only visible if a part of the table is hidden.</summary>
    public sealed class SideBar : Decorator
    {
        private readonly ScrollBar _bar = new ScrollBar { Orientation = Orientation.Horizontal };
        private WideTable _table;
        private bool _isUpdating;

        public SideBar()
        {
            Visibility = Visibility.Collapsed;
            Child = _bar;
            _bar.ValueChanged += delegate { if (!_isUpdating && _table != null) { _table.ScrollToHorizontalOffset(_bar.Value); } };
        }

        internal void Show(WideTable table)
        {
            _isUpdating = true;
            _table = table;
            _bar.Maximum = table.ScrollableWidth;
            _bar.ViewportSize = table.ViewportWidth;
            _bar.LargeChange = Math.Max(1, table.ViewportWidth);
            _bar.Value = table.HorizontalOffset;
            _isUpdating = false;
            Visibility = table.ScrollableWidth > 0.5 ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
