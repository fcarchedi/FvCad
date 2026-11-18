using System.Windows;
using System.Windows.Controls;

namespace FvCad;

public partial class AttachmentsWindow : Window
{
    private readonly List<AttachmentData> _attachments;

    public AttachmentsWindow(List<AttachmentData> attachments)
    {
        InitializeComponent();
        _attachments = attachments;
        RefreshList();
        AttachmentsList.SelectionChanged += (_, _) =>
            RemoveButton.IsEnabled = AttachmentsList.SelectedItem is not null;
    }

    private void RefreshList()
    {
        AttachmentsList.Items.Clear();
        foreach (var attachment in _attachments)
        {
            AttachmentsList.Items.Add(attachment.FileName);
        }

        if (_attachments.Count == 0)
        {
            AttachmentsList.Items.Add("Nessun allegato caricato.");
            AttachmentsList.IsEnabled = false;
        }
        else
        {
            AttachmentsList.IsEnabled = true;
        }

        RemoveButton.IsEnabled = false;
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (AttachmentsList.SelectedIndex < 0 || AttachmentsList.SelectedIndex >= _attachments.Count)
        {
            return;
        }

        var fileName = _attachments[AttachmentsList.SelectedIndex].FileName;
        if (MessageBox.Show(
                this,
                $"Rimuovere l'allegato \"{fileName}\" dal progetto?",
                "Rimuovi allegato",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        _attachments.RemoveAt(AttachmentsList.SelectedIndex);
        RefreshList();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
