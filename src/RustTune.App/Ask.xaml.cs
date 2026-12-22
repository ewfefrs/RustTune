using System.Windows;

namespace RustTune.App;

/// <summary>A question in the program's own style. Buttons say what they do.</summary>
public partial class Ask : Window
{
    private Ask() => InitializeComponent();

    private void Yes_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    public static bool Confirm(Window owner, string head, string text, string yes, string no)
    {
        var w = new Ask { Owner = owner, Title = head };
        w.Head.Text = head;
        w.Text.Text = text;
        w.Yes.Content = yes;
        w.No.Content = no;
        w.Loaded += (_, _) => w.No.Focus();
        return w.ShowDialog() == true;
    }
}
