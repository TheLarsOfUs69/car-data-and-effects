using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace User.CarDataPlugin
{
    public enum ReleaseNoteKind { Text, Head, Item }

    /// <summary>Paragraph, subheading or list item of a release note.</summary>
    public sealed class ReleaseNoteLine
    {
        public ReleaseNoteLine(ReleaseNoteKind kind, string text) { Kind = kind; Text = text; }
        public ReleaseNoteKind Kind { get; }
        /// <summary>May contain **bold** and `code`, see <see cref="ReleaseText"/>.</summary>
        public string Text { get; internal set; }
    }

    /// <summary>One version of the changelog, in the order of the file (newest first).</summary>
    public sealed class ReleaseNote
    {
        private static readonly Regex Heading = new Regex(@"^## \[(.+?)\](?:\s*-\s*(.*))?$", RegexOptions.Compiled);

        public string Version { get; private set; }
        public string Date { get; private set; }
        public bool IsInstalled { get; private set; }
        /// <summary>Whether the notes are visible; at first only those of the installed version.</summary>
        public bool IsExpanded { get; set; }
        public IList<ReleaseNoteLine> Lines { get; } = new List<ReleaseNoteLine>();

        /// <summary>Reads the changelog that is embedded in the plugin.</summary>
        public static IList<ReleaseNote> Load(Assembly assembly, string resourceName, string installedVersion)
        {
            using (var stream = assembly.GetManifestResourceStream(resourceName))
            {
                if (stream == null) { throw new FileNotFoundException("Resource not found: " + resourceName); }
                using (var reader = new StreamReader(stream)) { return Parse(reader.ReadToEnd(), installedVersion); }
            }
        }

        /// <summary>
        /// Understands what the changelogs use: "## [version] - date", "### subheading", "- item" and paragraphs, also over several lines.
        /// Everything above the first version is ignored.
        /// </summary>
        public static IList<ReleaseNote> Parse(string markdown, string installedVersion)
        {
            var notes = new List<ReleaseNote>();
            ReleaseNote note = null;
            ReleaseNoteLine open = null;
            foreach (var raw in (markdown ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                var line = raw.Trim();
                var heading = Heading.Match(line);
                if (heading.Success)
                {
                    note = new ReleaseNote { Version = heading.Groups[1].Value, Date = heading.Groups[2].Value.Trim() };
                    note.IsInstalled = string.Equals(note.Version, installedVersion, StringComparison.OrdinalIgnoreCase);
                    note.IsExpanded = note.IsInstalled;
                    notes.Add(note);
                    open = null;
                }
                else if (note == null) { continue; }
                else if (line.Length == 0) { open = null; }
                else if (line.StartsWith("### ", StringComparison.Ordinal))
                {
                    note.Lines.Add(new ReleaseNoteLine(ReleaseNoteKind.Head, line.Substring(4).Trim()));
                    open = null;
                }
                else if (line.StartsWith("- ", StringComparison.Ordinal))
                {
                    open = new ReleaseNoteLine(ReleaseNoteKind.Item, line.Substring(2).Trim());
                    note.Lines.Add(open);
                }
                else if (open != null) { open.Text += " " + line; }
                else
                {
                    open = new ReleaseNoteLine(ReleaseNoteKind.Text, line);
                    note.Lines.Add(open);
                }
            }
            return new ReadOnlyCollection<ReleaseNote>(notes);
        }
    }

    /// <summary>Attached property that shows text with **bold** and `code` in a TextBlock.</summary>
    public static class ReleaseText
    {
        private static readonly Regex Marks = new Regex(@"\*\*(.+?)\*\*|`(.+?)`", RegexOptions.Compiled);

        public static readonly DependencyProperty MarkupProperty =
            DependencyProperty.RegisterAttached("Markup", typeof(string), typeof(ReleaseText), new PropertyMetadata(null, Markup_Changed));

        public static string GetMarkup(DependencyObject element) { return (string)element.GetValue(MarkupProperty); }
        public static void SetMarkup(DependencyObject element, string value) { element.SetValue(MarkupProperty, value); }

        private static void Markup_Changed(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            var block = sender as TextBlock;
            if (block == null) { return; }
            block.Inlines.Clear();
            var text = e.NewValue as string ?? "";
            var position = 0;
            foreach (var mark in Marks.Matches(text).Cast<Match>())
            {
                if (mark.Index > position) { block.Inlines.Add(new Run(text.Substring(position, mark.Index - position))); }
                block.Inlines.Add(mark.Groups[1].Success
                    ? new Run(mark.Groups[1].Value) { FontWeight = FontWeights.SemiBold }
                    : new Run(mark.Groups[2].Value) { FontFamily = new FontFamily("Consolas") });
                position = mark.Index + mark.Length;
            }
            if (position < text.Length) { block.Inlines.Add(new Run(text.Substring(position))); }
        }
    }
}
