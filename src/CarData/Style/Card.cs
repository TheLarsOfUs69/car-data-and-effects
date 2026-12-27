using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace User.CarDataPlugin
{
    /// <summary>Section of the page: rounded area with a symbol, a heading and an optional hint behind an info symbol.</summary>
    public sealed class Card : HeaderedContentControl
    {
        public static readonly DependencyProperty IconProperty = DependencyProperty.Register("Icon", typeof(string), typeof(Card));
        public static readonly DependencyProperty InfoProperty = DependencyProperty.Register("Info", typeof(string), typeof(Card));
        public static readonly DependencyProperty NoteProperty = DependencyProperty.Register("Note", typeof(string), typeof(Card));
        public static readonly DependencyProperty ActionsProperty = DependencyProperty.Register("Actions", typeof(object), typeof(Card));
        public static readonly DependencyProperty ExtraProperty = DependencyProperty.Register("Extra", typeof(object), typeof(Card));

        public static readonly DependencyProperty IsCollapsibleProperty = DependencyProperty.Register("IsCollapsible", typeof(bool), typeof(Card));
        public static readonly DependencyProperty IsExpandedProperty = DependencyProperty.Register("IsExpanded", typeof(bool), typeof(Card),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

        public string Icon { get { return (string)GetValue(IconProperty); } set { SetValue(IconProperty, value); } }
        public string Info { get { return (string)GetValue(InfoProperty); } set { SetValue(InfoProperty, value); } }
        /// <summary>Discreet text behind the heading.</summary>
        public string Note { get { return (string)GetValue(NoteProperty); } set { SetValue(NoteProperty, value); } }
        /// <summary>Control directly behind the note, e.g. an UpdateMark.</summary>
        public object Extra { get { return GetValue(ExtraProperty); } set { SetValue(ExtraProperty, value); } }
        /// <summary>Controls at the right end of the heading.</summary>
        public object Actions { get { return GetValue(ActionsProperty); } set { SetValue(ActionsProperty, value); } }
        /// <summary>A click on the heading or its arrow shows or hides the content.</summary>
        public bool IsCollapsible { get { return (bool)GetValue(IsCollapsibleProperty); } set { SetValue(IsCollapsibleProperty, value); } }
        /// <summary>State of a collapsible card; bind it to a saved setting.</summary>
        public bool IsExpanded { get { return (bool)GetValue(IsExpandedProperty); } set { SetValue(IsExpandedProperty, value); } }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            var heading = GetTemplateChild("PART_Heading") as UIElement;
            if (heading != null) { heading.MouseLeftButtonDown += Heading_MouseLeftButtonDown; }
        }

        private void Heading_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!IsCollapsible) { return; }
            // Keeps the binding.
            SetCurrentValue(IsExpandedProperty, !IsExpanded);
            e.Handled = true;
        }
    }
}