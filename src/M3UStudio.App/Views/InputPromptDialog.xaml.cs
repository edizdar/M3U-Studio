using System.Windows;

namespace M3UStudio.App.Views;

public partial class InputPromptDialog : Window
{
    public string ValueText => CmbValue.Text.Trim();

    public InputPromptDialog(string title, string prompt, string initialValue = "", IEnumerable<string>? suggestions = null)
    {
        InitializeComponent();
        Title = title;
        LblPrompt.Text = prompt;
        if (suggestions != null)
        {
            foreach (string s in suggestions)
            {
                CmbValue.Items.Add(s);
            }
        }
        CmbValue.Text = initialValue;
        Loaded += (_, _) => CmbValue.Focus();
    }

    private void BtnOk_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    private void BtnCancel_Click(object sender, RoutedEventArgs e) => Close();
}
