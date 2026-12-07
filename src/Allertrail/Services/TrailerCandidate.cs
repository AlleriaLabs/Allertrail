namespace Allertrail.Services;

/// <summary>
/// A trailer candidate discovered from a metadata provider.
/// </summary>
public sealed record TrailerCandidate(
    string Name,
    string Site,
    string Key,
    string Url,
    string? Language,
    string? Official,
    int? Size);
