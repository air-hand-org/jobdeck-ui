namespace ui.Bff.Components;

public sealed class DemoLink
{
    public DemoLink(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var url)
            || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException("DEMO_URL must be an absolute HTTP(S) URL.");
        }

        Url = url.AbsoluteUri;
    }

    public string Url { get; }
}