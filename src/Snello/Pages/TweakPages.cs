using System.Windows;
using System.Windows.Controls;
using Snello.Core;
using Snello.Ui;

namespace Snello.Pages;

/// <summary>Intestazione comune delle pagine: titolo + spiegazione.</summary>
public static class PageShell
{
    public static Grid Build(string title, string subtitle, UIElement content)
    {
        var g = new Grid { Margin = new Thickness(28, 8, 28, 20) };
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        head.Children.Add(new TextBlock { Text = L.T(title), Style = (Style)Application.Current.FindResource("PageTitle") });
        head.Children.Add(new TextBlock { Text = L.T(subtitle), Style = (Style)Application.Current.FindResource("Desc"), FontSize = 13.5, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left });
        g.Children.Add(head);
        Grid.SetRow((FrameworkElement)content, 1);
        g.Children.Add(content);
        return g;
    }
}

public abstract class TweakPageBase : Page, ILoadablePage
{
    protected readonly TweakListView List = new();
    public Task Loading { get; }

    protected TweakPageBase(string title, string subtitle, IEnumerable<Tweak> tweaks, bool profiles = true)
    {
        List.PageName = title;
        List.ShowProfiles = profiles;
        Content = PageShell.Build(title, subtitle, List);
        Loading = List.Load(tweaks);
    }
}

public sealed class PrivacyPage() : TweakPageBase("Privacy",
    "Riduce i dati che Windows invia a Microsoft e toglie pubblicità e suggerimenti. Gli interruttori mostrano lo stato reale del PC: se hai già fatto una modifica a mano, la trovi già accesa.",
    Catalog.Privacy);

public sealed class DebloatPage() : TweakPageBase("Debloat",
    "Rimuove app preinstallate, componenti e funzionalità che non usi. Scegli un profilo oppure accendi/spegni le singole voci. Le app già rimosse (anche con altri programmi) risultano già attive.",
    Catalog.Debloat);

public sealed class ServicesPage() : TweakPageBase("Servizi",
    "Disattiva i servizi di Windows che girano in background senza servirti: meno processi, meno RAM, avvio più rapido. I servizi essenziali (rete, audio, Defender…) non sono in elenco, quindi non si possono spegnere per errore.",
    Catalog.Services);
