namespace Allertrail.Services;

/// <summary>
/// XML-serializable trailer candidate discovered from a metadata provider.
/// YouTube metadata is verified through the provider's public oEmbed endpoint;
/// this does not grant permission to download or copy the hosted video.
/// </summary>
public sealed class TrailerCandidate
{
    public string Name { get; set; } = string.Empty;
    public string Site { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string? Language { get; set; }
    public string? Official { get; set; }
    public int? Size { get; set; }
    public string? VerifiedVideoTitle { get; set; }
    public string? Uploader { get; set; }
    public bool MetadataVerified { get; set; }
}
