namespace YasPortal.Infrastructure.Persistence;

/// <summary>A lookup entry: an id plus the text shown in a pick-list or search-as-you-type box.</summary>
public sealed record LookupItem(Guid Id, string Text);
