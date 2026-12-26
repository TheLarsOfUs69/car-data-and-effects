using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace User.CarDataPlugin
{
    /// <summary>
    /// Shows two sections side by side with the same width. If there is not enough space, the second one is below
    /// the first; a section without a visible neighbor uses the whole width.
    /// </summary>
    public sealed class ColumnsPanel : Panel
    {
        private const double MinColumnWidth = 420;
        private const double DefaultGap = 28;
        private const double RowGap = 10;

        /// <summary>Space between the columns. Within a section, a larger one compensates for the padding of the section.</summary>
        public double ColumnGap { get; set; } = DefaultGap;

        private List<UIElement> VisibleChildren
        {
            get { return InternalChildren.Cast<UIElement>().Where(c => c != null && c.Visibility != Visibility.Collapsed).ToList(); }
        }

        private bool IsSideBySide(int count, double width)
        {
            return count == 2 && !double.IsInfinity(width) && width + ColumnGap >= 2 * (MinColumnWidth + DefaultGap);
        }

        protected override Size MeasureOverride(Size available)
        {
            var children = VisibleChildren;
            var sideBySide = IsSideBySide(children.Count, available.Width);
            var width = sideBySide ? (available.Width - ColumnGap) / 2 : available.Width;
            foreach (var child in children) { child.Measure(new Size(width, double.PositiveInfinity)); }
            if (children.Count == 0) { return new Size(); }
            return sideBySide
                ? new Size(available.Width, children.Max(c => c.DesiredSize.Height))
                : new Size(children.Max(c => c.DesiredSize.Width), children.Sum(c => c.DesiredSize.Height) + RowGap * (children.Count - 1));
        }

        protected override Size ArrangeOverride(Size final)
        {
            var children = VisibleChildren;
            if (IsSideBySide(children.Count, final.Width))
            {
                var width = (final.Width - ColumnGap) / 2;
                children[0].Arrange(new Rect(0, 0, width, final.Height));
                children[1].Arrange(new Rect(width + ColumnGap, 0, width, final.Height));
                return final;
            }
            var top = 0.0;
            foreach (var child in children)
            {
                child.Arrange(new Rect(0, top, Math.Max(0, final.Width), child.DesiredSize.Height));
                top += child.DesiredSize.Height + RowGap;
            }
            return final;
        }
    }
}
