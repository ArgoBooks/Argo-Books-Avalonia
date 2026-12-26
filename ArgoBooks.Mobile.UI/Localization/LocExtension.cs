using Avalonia;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace ArgoBooks.Mobile.UI.Localization;

/// <summary>Markup for translated text, {loc:Loc 'Save changes'}, with an apostrophe written as a break between parts: {loc:Loc 'Won','t fit'}.</summary>
public sealed class LocExtension : MarkupExtension
{
    public LocExtension() { }

    public LocExtension(string key) => Key = key;

    public LocExtension(string part1, string part2) => Key = $"{part1}'{part2}";

    public LocExtension(string part1, string part2, string part3) => Key = $"{part1}'{part2}'{part3}";

    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        if (string.IsNullOrEmpty(Key))
            return string.Empty;
        if (serviceProvider.GetService(typeof(IProvideValueTarget)) is IProvideValueTarget { TargetObject: AvaloniaObject target, TargetProperty: AvaloniaProperty property })
            LocRefresh.Register(target, property, Key);
        return PhoneLanguage.Translate(Key);
    }
}

/// <summary>Rewrites the text markup set when the language changes while its page is open.</summary>
internal static class LocRefresh
{
    private sealed record Entry(WeakReference<AvaloniaObject> Target, AvaloniaProperty Property, string Key);

    private static readonly List<Entry> Entries = [];
    private static bool _listening;

    public static void Register(AvaloniaObject target, AvaloniaProperty property, string key)
    {
        lock (Entries)
        {
            if (!_listening)
            {
                PhoneLanguage.Changed += (_, _) => Dispatcher.UIThread.Post(Refresh);
                _listening = true;
            }
            // Pages come and go, so the texts of closed ones are dropped now and then rather than only on a change.
            if (Entries.Count % 512 == 511)
                Entries.RemoveAll(e => !e.Target.TryGetTarget(out _));
            Entries.Add(new Entry(new WeakReference<AvaloniaObject>(target), property, key));
        }
    }

    private static void Refresh()
    {
        List<(AvaloniaObject Target, Entry Entry)> live = [];
        lock (Entries)
        {
            Entries.RemoveAll(e => !e.Target.TryGetTarget(out _));
            foreach (var entry in Entries)
            {
                if (entry.Target.TryGetTarget(out var target))
                    live.Add((target, entry));
            }
        }
        foreach (var (target, entry) in live)
            target.SetValue(entry.Property, PhoneLanguage.Translate(entry.Key));
    }
}
