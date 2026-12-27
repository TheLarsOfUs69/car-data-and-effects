using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace User.CarDataPlugin
{
    /// <summary>
    /// Places the tabs side by side over the whole width. They have the same width while the longest one fits; otherwise every tab is as wide
    /// as its text and the remaining space is shared equally. Only if even that is not enough, the longest texts are shortened.
    /// </summary>
    public sealed class TabBar : Panel
    {
        /// <summary>Additional space a tab needs beside its text before all tabs may have the same width.</summary>
        private const double Comfort = 8;

        private double[] _natural = new double[0];

        /// <summary>Widths of the tabs for the available width; 0 stays 0 (hidden tab).</summary>
        internal static double[] Distribute(double[] natural, double width)
        {
            var count = natural.Count(n => n > 0);
            if (count == 0) { return natural; }
            var longest = natural.Max();
            if (longest + Comfort <= width / count) { return natural.Select(n => n > 0 ? width / count : 0).ToArray(); }

            var rest = width - natural.Sum();
            if (rest >= 0) { return natural.Select(n => n > 0 ? n + rest / count : 0).ToArray(); }

            // Short tabs keep their width, the longer ones share what remains
            var limit = 0.0;
            var left = Math.Max(0, width);
            var open = count;
            foreach (var n in natural.Where(n => n > 0).OrderBy(n => n))
            {
                limit = left / open;
                if (n > limit) { break; }
                left -= n;
                open--;
            }
            return natural.Select(n => Math.Min(n, limit)).ToArray();
        }

        protected override Size MeasureOverride(Size available)
        {
            var children = InternalChildren.Cast<UIElement>().ToList();
            foreach (var child in children) { child.Measure(new Size(double.PositiveInfinity, available.Height)); }
            _natural = children.Select(c => c.DesiredSize.Width).ToArray();
            if (children.Count == 0) { return new Size(); }
            if (double.IsInfinity(available.Width)) { return new Size(_natural.Sum(), children.Max(c => c.DesiredSize.Height)); }

            var widths = Distribute(_natural, available.Width);
            for (var i = 0; i < children.Count; i++) { children[i].Measure(new Size(widths[i], available.Height)); }
            return new Size(available.Width, children.Max(c => c.DesiredSize.Height));
        }

        protected override Size ArrangeOverride(Size final)
        {
            var widths = Distribute(_natural, final.Width);
            var left = 0.0;
            for (var i = 0; i < InternalChildren.Count && i < widths.Length; i++)
            {
                InternalChildren[i].Arrange(new Rect(left, 0, widths[i], final.Height));
                left += widths[i];
            }
            return final;
        }
    }
}
