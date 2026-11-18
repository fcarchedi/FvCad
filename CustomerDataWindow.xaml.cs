using System.Windows;

namespace FvCad;

public partial class CustomerDataWindow : Window
{
    public string CommittenteCliente => CommittenteClienteBox.Text.Trim();
    public string IndirizzoCantiere => IndirizzoCantiereBox.Text.Trim();
    public string Referente => ReferenteBox.Text.Trim();
    public string ContattoReferente => ContattoReferenteBox.Text.Trim();
    public string CodicePod => CodicePodBox.Text.Trim();

    public CustomerDataWindow(ProjectData projectData)
    {
        InitializeComponent();
        CommittenteClienteBox.Text = projectData.CommittenteCliente;
        IndirizzoCantiereBox.Text = projectData.IndirizzoCantiere;
        ReferenteBox.Text = projectData.Referente;
        ContattoReferenteBox.Text = projectData.ContattoReferente;
        CodicePodBox.Text = projectData.CodicePod;
        Loaded += (_, _) => CommittenteClienteBox.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
