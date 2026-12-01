using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace M3UStudio.Core.Models;

public enum LinkCheckStatus
{
    Unknown,
    Checking,
    Online,
    Offline,
    Timeout,
    Error
}

public sealed class ChannelItem : INotifyPropertyChanged
{
    private int _orderIndex;
    private bool _isIncluded = true;
    private string _name = string.Empty;
    private string _group = string.Empty;
    private string _url = string.Empty;
    private string _tvgId = string.Empty;
    private string _tvgName = string.Empty;
    private string _tvgLogo = string.Empty;
    private string _tvgLogoSmall = string.Empty;
    private string _parentCode = string.Empty;
    private string _audioTrack = string.Empty;
    private string _tvgRec = string.Empty;
    private string _duration = "-1";
    private string _e2Reference = "4097:0:1:0:0:0:0:0:0:0:";
    private LinkCheckStatus _linkStatus = LinkCheckStatus.Unknown;
    private int? _httpStatusCode;
    private int? _latencyMs;
    private string _statusDetail = string.Empty;

    public Guid Id { get; init; } = Guid.NewGuid();

    public int OrderIndex
    {
        get => _orderIndex;
        set => SetField(ref _orderIndex, value);
    }

    public bool IsIncluded
    {
        get => _isIncluded;
        set => SetField(ref _isIncluded, value);
    }

    public string Name
    {
        get => _name;
        set => SetField(ref _name, value ?? string.Empty);
    }

    public string Group
    {
        get => _group;
        set => SetField(ref _group, value ?? string.Empty);
    }

    public string Url
    {
        get => _url;
        set => SetField(ref _url, value ?? string.Empty);
    }

    public string TvgId
    {
        get => _tvgId;
        set => SetField(ref _tvgId, value ?? string.Empty);
    }

    public string TvgName
    {
        get => _tvgName;
        set => SetField(ref _tvgName, value ?? string.Empty);
    }

    public string TvgLogo
    {
        get => _tvgLogo;
        set => SetField(ref _tvgLogo, value ?? string.Empty);
    }

    public string TvgLogoSmall
    {
        get => _tvgLogoSmall;
        set => SetField(ref _tvgLogoSmall, value ?? string.Empty);
    }

    public string ParentCode
    {
        get => _parentCode;
        set => SetField(ref _parentCode, value ?? string.Empty);
    }

    public string AudioTrack
    {
        get => _audioTrack;
        set => SetField(ref _audioTrack, value ?? string.Empty);
    }

    public string TvgRec
    {
        get => _tvgRec;
        set => SetField(ref _tvgRec, value ?? string.Empty);
    }

    public string Duration
    {
        get => _duration;
        set => SetField(ref _duration, string.IsNullOrWhiteSpace(value) ? "-1" : value);
    }

    public string E2Reference
    {
        get => _e2Reference;
        set => SetField(ref _e2Reference, string.IsNullOrWhiteSpace(value) ? "4097:0:1:0:0:0:0:0:0:0:" : value);
    }

    public Dictionary<string, string> ExtraAttributes { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> ExtraLines { get; init; } = new();

    public LinkCheckStatus LinkStatus
    {
        get => _linkStatus;
        set
        {
            if (SetField(ref _linkStatus, value))
            {
                OnPropertyChanged(nameof(LinkStatusText));
            }
        }
    }

    public int? HttpStatusCode
    {
        get => _httpStatusCode;
        set => SetField(ref _httpStatusCode, value);
    }

    public int? LatencyMs
    {
        get => _latencyMs;
        set
        {
            if (SetField(ref _latencyMs, value))
            {
                OnPropertyChanged(nameof(LatencyText));
            }
        }
    }

    public string StatusDetail
    {
        get => _statusDetail;
        set => SetField(ref _statusDetail, value ?? string.Empty);
    }

    public string LinkStatusText => LinkStatus switch
    {
        LinkCheckStatus.Online => "Çevrimiçi",
        LinkCheckStatus.Offline => "Çevrimdışı",
        LinkCheckStatus.Checking => "Kontrol...",
        LinkCheckStatus.Timeout => "Zaman Aşımı",
        LinkCheckStatus.Error => "Hata",
        _ => "Bilinmiyor"
    };

    public string LatencyText => LatencyMs.HasValue ? $"{LatencyMs.Value} ms" : "-";

    public ChannelItem Clone(bool newId = true)
    {
        return new ChannelItem
        {
            Id = newId ? Guid.NewGuid() : Id,
            OrderIndex = OrderIndex,
            IsIncluded = IsIncluded,
            Name = Name,
            Group = Group,
            Url = Url,
            TvgId = TvgId,
            TvgName = TvgName,
            TvgLogo = TvgLogo,
            TvgLogoSmall = TvgLogoSmall,
            ParentCode = ParentCode,
            AudioTrack = AudioTrack,
            TvgRec = TvgRec,
            Duration = Duration,
            E2Reference = E2Reference,
            ExtraAttributes = new Dictionary<string, string>(ExtraAttributes, StringComparer.OrdinalIgnoreCase),
            ExtraLines = new List<string>(ExtraLines),
            LinkStatus = LinkStatus,
            HttpStatusCode = HttpStatusCode,
            LatencyMs = LatencyMs,
            StatusDetail = StatusDetail
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
