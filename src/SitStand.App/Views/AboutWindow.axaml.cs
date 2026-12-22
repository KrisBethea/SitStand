using Avalonia.Controls;

namespace SitStand.App.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        CloseButton.Click += (_, _) => Close();
    }
}
