using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Spaceful.Core.Licensing;

namespace Spaceful.App.Infrastructure;

/// <summary>The upgrade dialog and purchase outcomes. Premium is only ever granted by <see cref="ILicenseService"/>.</summary>
public static class PremiumFlow
{
    private static readonly (string Glyph, string Title, string Detail)[] Benefits =
    [
        ("", "Duplicate finder", "Find byte-identical copies anywhere and reclaim the space."),
        ("", "Full storage analysis", "Unlimited results, treemap drill-down and exportable reports."),
        ("", "Smart organisation", "Tidy Downloads and sort folders by type, with one-click undo."),
        ("", "Advanced filtering", "Custom size thresholds, type filters and batch clean-up."),
    ];

    public static async Task ShowUpgradeAsync(ILicenseService license, string? reason = null)
    {
        if (license.Current.IsPremium || Dialogs.Root is null)
        {
            return;
        }

        var priceText = Dialogs.Styled("Checking price…", "SpacefulSecondaryStyle");
        var content = new StackPanel { Spacing = 18, MaxWidth = 440 };

        if (reason is not null)
        {
            content.Children.Add(Dialogs.Styled(reason, "SpacefulSecondaryStyle"));
        }

        var list = new StackPanel { Spacing = 14 };
        foreach (var (glyph, title, detail) in Benefits)
        {
            var row = new Grid { ColumnSpacing = 14 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) });
            var text = new StackPanel { Spacing = 1 };
            var heading = Dialogs.Styled(title, "SpacefulBodyStyle");
            heading.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            text.Children.Add(heading);
            text.Children.Add(Dialogs.Styled(detail, "SpacefulSecondaryStyle"));
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            list.Children.Add(row);
        }

        content.Children.Add(list);
        var footer = new StackPanel { Spacing = 2 };
        var oneTime = Dialogs.Styled("One-time purchase. No subscription.", "SpacefulBodyStyle");
        oneTime.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        footer.Children.Add(oneTime);
        footer.Children.Add(priceText);
        content.Children.Add(footer);

        var dialog = Dialogs.Create("Spaceful Premium", content, "Buy in Microsoft Store", "Not now");
        dialog.SecondaryButtonText = "Restore purchase";
        dialog.DefaultButton = ContentDialogButton.Primary;

        _ = LoadPriceAsync(license, priceText);
        var result = await Dialogs.ShowAsync(dialog);
        if (result == ContentDialogResult.Primary)
        {
            await PurchaseAsync(license);
        }
        else if (result == ContentDialogResult.Secondary)
        {
            await RestoreAsync(license);
        }
    }

    public static async Task PurchaseAsync(ILicenseService license)
    {
        var outcome = await license.PurchaseAsync();
        switch (outcome)
        {
            case PurchaseOutcome.Unlocked:
                await Dialogs.InfoAsync("Welcome to Spaceful Premium", "Thank you. Every premium feature is now unlocked, here and on any PC signed in to Microsoft Store with the same account.");
                break;
            case PurchaseOutcome.Cancelled:
            case PurchaseOutcome.AlreadyInProgress:
                break; // the user chose not to buy, or a purchase window is already open
            case PurchaseOutcome.PendingVerification:
                await Dialogs.InfoAsync("Purchase received", "Microsoft Store hasn't confirmed your licence yet. This can take a few minutes, for example while a payment is processed. Premium unlocks automatically once it's confirmed, or choose Restore purchase in Settings.");
                break;
            case PurchaseOutcome.NetworkError:
                await Dialogs.InfoAsync("You're offline", "Spaceful couldn't reach Microsoft Store. Check your connection and try again. You haven't been charged.");
                break;
            case PurchaseOutcome.StoreUnavailable:
                await Dialogs.InfoAsync("Microsoft Store isn't available", "Purchases are only possible in the version of Spaceful installed from Microsoft Store.");
                break;
            default:
                await Dialogs.InfoAsync("Something went wrong", "Microsoft Store couldn't complete the purchase. Please try again later. If you were charged, choose Restore purchase in Settings.");
                break;
        }
    }

    public static async Task RestoreAsync(ILicenseService license)
    {
        var snapshot = await license.RefreshAsync();
        if (snapshot.IsPremium)
        {
            await Dialogs.InfoAsync("Purchase restored", "Spaceful Premium is active.");
            return;
        }

        string message = snapshot.LastQueryStatus switch
        {
            StoreQueryStatus.NetworkError => "Spaceful couldn't reach Microsoft Store. Check your connection and try again.",
            StoreQueryStatus.NotAvailable => "Licences can only be checked in the version of Spaceful installed from Microsoft Store.",
            StoreQueryStatus.ServiceError => "Microsoft Store didn't respond. Please try again later.",
            _ => "Microsoft Store didn't find a Spaceful Premium purchase for the account signed in to the Store app.",
        };
        await Dialogs.InfoAsync("No purchase found", message);
    }

    private static async Task LoadPriceAsync(ILicenseService license, TextBlock target)
    {
        var product = await license.GetProductAsync();
        target.DispatcherQueue.TryEnqueue(() => target.Text = product is null
            ? "The price is shown in Microsoft Store before you confirm."
            : $"{product.FormattedPrice}, yours to keep.");
    }
}
