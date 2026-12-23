using System.Windows.Input;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>A way to reach someone: the number, address or link, what a tap does, and an optional second action such as Text beside Call.</summary>
public sealed record ContactLine(Geometry Icon, string Text, string Label, ICommand? Command, Geometry? SecondIcon = null, ICommand? SecondCommand = null, string? SecondLabel = null)
{
    public bool HasSecond => SecondCommand is not null;

    public bool HasCommand => Command is not null;

    public bool ShowDivider { get; init; }
}

/// <summary>A quote line: what it is, quantity times price under it, and its amount.</summary>
public sealed record ItemLine(string Title, string? Detail, string Amount);

/// <summary>Subtotal, a tax or the total under a quote's lines.</summary>
public sealed record TotalLine(string Label, string Amount, bool IsTotal = false);

/// <summary>A titled card of rows on a detail page, such as Invoices or Recent expenses.</summary>
public sealed record DetailSection(string Title, IReadOnlyList<ContactRow> Rows, string? Footer = null)
{
    public bool HasFooter => !string.IsNullOrEmpty(Footer);
}

/// <summary>Everything a contacts detail page shows, built in one go from the books so the page never shows half an update.</summary>
public sealed class DetailContent
{
    public required string Name { get; init; }

    public string? Subtitle { get; init; }

    /// <summary>The avatar's name for people and companies; null shows the icon tile instead.</summary>
    public string? AvatarName { get; init; }

    public Geometry? Icon { get; init; }

    public int IconTint { get; init; }

    public string? HeroLabel { get; init; }

    public decimal? HeroAmount { get; init; }

    public MoneyDirection HeroDirection { get; init; }

    /// <summary>The hero as text, for an amount in another currency or when there is no amount.</summary>
    public string? HeroText { get; init; }

    public string? PillText { get; init; }

    public PillKind PillKind { get; init; }

    public Geometry? PillIcon { get; init; }

    public string? HeroNote { get; init; }

    public string? ActionText { get; init; }

    public Geometry? ActionIcon { get; init; }

    public ICommand? ActionCommand { get; internal set; }

    public IReadOnlyList<ContactLine> ContactLines { get; init; } = [];

    public IReadOnlyList<Fact> Facts { get; init; } = [];

    public IReadOnlyList<ItemLine> Items { get; init; } = [];

    public IReadOnlyList<TotalLine> Totals { get; init; } = [];

    public string? ItemsNote { get; init; }

    public IReadOnlyList<DetailSection> Sections { get; init; } = [];

    public string NotesTitle { get; init; } = ContactsText.SectionNotes;

    public string? Notes { get; init; }

    public bool HasSubtitle => !string.IsNullOrWhiteSpace(Subtitle);

    public bool UsesAvatar => Icon is null;

    public bool UsesIcon => Icon is not null;

    public bool HasHeroLabel => !string.IsNullOrEmpty(HeroLabel);

    public bool HasHeroAmount => HeroAmount is not null && HeroText is null;

    public bool HasHeroText => HeroText is not null;

    public bool HasPill => !string.IsNullOrEmpty(PillText);

    public bool HasHeroNote => !string.IsNullOrEmpty(HeroNote);

    public bool HasAction => !string.IsNullOrEmpty(ActionText);

    public bool HasContact => ContactLines.Count > 0;

    public bool HasFacts => Facts.Count > 0;

    public bool HasItems => Items.Count > 0;

    public bool HasItemsNote => !string.IsNullOrEmpty(ItemsNote);

    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);
}
