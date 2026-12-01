using System.Windows;
using M3UStudio.Core.Models;

namespace M3UStudio.App.Views;

public partial class AddChannelDialog : Window
{
    private readonly Action<ChannelItem> _onAddChannel;

    public AddChannelDialog(IEnumerable<string> existingGroups, string? defaultGroup, Action<ChannelItem> onAddChannel)
    {
        InitializeComponent();
        _onAddChannel = onAddChannel;

        foreach (string g in existingGroups)
        {
            CmbGroup.Items.Add(g);
        }
        if (!string.IsNullOrWhiteSpace(defaultGroup))
        {
            CmbGroup.Text = defaultGroup;
        }
        TxtName.Focus();
    }

    private void BtnAdd_Click(object sender, RoutedEventArgs e)
    {
        string name = TxtName.Text.Trim();
        string url = TxtUrl.Text.Trim();
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url))
        {
            MessageBox.Show("Kanal adı ve yayın linki zorunludur.", "Eksik Bilgi", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var item = new ChannelItem
        {
            Name = name,
            Group = CmbGroup.Text.Trim(),
            Url = url,
            TvgId = TxtTvgId.Text.Trim(),
            TvgName = TxtTvgName.Text.Trim(),
            TvgLogo = TxtTvgLogo.Text.Trim(),
            TvgLogoSmall = TxtTvgLogoSmall.Text.Trim(),
            ParentCode = TxtParentCode.Text.Trim(),
            AudioTrack = TxtAudioTrack.Text.Trim(),
            TvgRec = TxtTvgRec.Text.Trim(),
            Duration = string.IsNullOrWhiteSpace(TxtDuration.Text) ? "-1" : TxtDuration.Text.Trim(),
            E2Reference = string.IsNullOrWhiteSpace(TxtE2Ref.Text) ? "4097:0:1:0:0:0:0:0:0:0:" : TxtE2Ref.Text.Trim(),
            IsIncluded = true
        };

        _onAddChannel(item);

        if (ChkAutoReset.IsChecked == true)
        {
            TxtName.Clear();
            TxtUrl.Clear();
            TxtTvgId.Clear();
            TxtTvgName.Clear();
            TxtTvgLogo.Clear();
            TxtTvgLogoSmall.Clear();
            TxtParentCode.Clear();
            TxtAudioTrack.Clear();
            TxtTvgRec.Clear();
            TxtDuration.Text = "-1";
            TxtE2Ref.Text = "4097:0:1:0:0:0:0:0:0:0:";
            TxtName.Focus();
        }
        else
        {
            DialogResult = true;
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
