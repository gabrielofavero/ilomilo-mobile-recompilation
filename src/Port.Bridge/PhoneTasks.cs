using Port.Bridge;

namespace Microsoft.Phone.Tasks;

public enum MarketplaceContentType
{
    Applications = 0,
    Music = 1
}

public sealed class MarketplaceDetailTask
{
    public MarketplaceContentType ContentType { get; set; }

    public void Show() => throw Unavailable.Service("MarketplaceDetailTask.Show", "Windows Phone Marketplace is unavailable in this host.");
}

public sealed class EmailComposeTask
{
    public string? Subject { get; set; }
    public string? Body { get; set; }

    public void Show() => throw Unavailable.Service("EmailComposeTask.Show", "The host has no email composer.");
}
