using System.Windows;
using System.Windows.Controls;

namespace User.CarDataPlugin
{
    /// <summary>Section of the page: rounded area with a symbol, a heading and an optional hint behind an info symbol.</summary>
    public sealed class Card : HeaderedContentControl
    {
        public static readonly DependencyProperty IconProperty = DependencyProperty.Register("Icon", typeof(string), typeof(Card));
        public static readonly DependencyProperty InfoProperty = DependencyProperty.Register("Info", typeof(string), typeof(Card));
        public static readonly DependencyProperty NoteProperty = DependencyProperty.Register("Note", typeof(string), typeof(Card));
        public static readonly DependencyProperty ActionsProperty = DependencyProperty.Register("Actions", typeof(object), typeof(Card));

        public string Icon { get { return (string)GetValue(IconProperty); } set { SetValue(IconProperty, value); } }
        public string Info { get { return (string)GetValue(InfoProperty); } set { SetValue(InfoProperty, value); } }
        /// <summary>Discreet text behind the heading.</summary>
        public string Note { get { return (string)GetValue(NoteProperty); } set { SetValue(NoteProperty, value); } }
        /// <summary>Controls at the right end of the heading.</summary>
        public object Actions { get { return GetValue(ActionsProperty); } set { SetValue(ActionsProperty, value); } }
    }
}