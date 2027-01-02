namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>One fact in a facts card: a caption label, the value, and an optional quiet note under it.</summary>
public sealed record Fact(string Label, string Value, string? Note = null);
