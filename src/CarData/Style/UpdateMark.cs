using System.Windows;
using System.Windows.Controls;

namespace User.CarDataPlugin
{
    /// <summary>
    /// Dot behind the version: green = current, red = update available, yellow = check failed. The text (Content) is only visible
    /// with red and yellow. Invisible until the first check.
    /// </summary>
    public sealed class UpdateMark : Button
    {
        public static readonly DependencyProperty StateProperty = DependencyProperty.Register("State", typeof(UpdateState), typeof(UpdateMark));

        public UpdateState State { get { return (UpdateState)GetValue(StateProperty); } set { SetValue(StateProperty, value); } }
    }
}
