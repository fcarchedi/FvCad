using System.Windows;
using System.Windows.Controls;

namespace FvCad;

public partial class UserManualWindow : Window
{
    public UserManualWindow()
    {
        InitializeComponent();
    }

    private void Chapter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string name } || FindName(name) is not FrameworkElement chapter)
        {
            throw new InvalidOperationException("Capitolo del manuale non trovato.");
        }

        chapter.Focus();
        var position = chapter.TranslatePoint(new Point(0, 0), ManualScrollViewer);
        ManualScrollViewer.ScrollToVerticalOffset(ManualScrollViewer.VerticalOffset + position.Y);
    }
}
