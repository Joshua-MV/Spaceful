using System.Collections.ObjectModel;
using Spaceful.App.Infrastructure;
using Spaceful.Core.Diagnostics;
using Spaceful.Core.FileSystem;
using Spaceful.Core.Licensing;
using Spaceful.Core.Organisation;

namespace Spaceful.App.ViewModels;

public sealed class RuleItem(OrganisationRule rule)
{
    public OrganisationRule Rule { get; } = rule;

    public string Title => Rule.Title;

    public string Description => Rule.Description;

    public string Glyph => Rule.Glyph;

    public string TargetText => Rule.Target == RuleTarget.Downloads ? "Downloads" : "A folder you choose";

    public override string ToString() => Title;
}

public sealed class MoveRow(PlannedMove move) : ObservableObject
{
    public PlannedMove Move { get; } = move;

    public bool Include { get; set => SetProperty(ref field, value); } = true;

    public string Name => Move.FileName;

    public string Destination => Move.DestinationFolderName;

    public string RenameNote => Move.IsRenamed ? $"Will be named “{Path.GetFileName(Move.Destination)}” to avoid replacing a file" : string.Empty;

    public bool IsRenamed => Move.IsRenamed;

    public string SizeText => Fmt.Bytes(Move.Size);

    public string ModifiedText => Fmt.Date(Move.LastWriteUtc);

    public string Glyph => Fmt.FileGlyph(Move.FileName);

    public override string ToString() => $"{Name} to {Destination}";
}

public sealed record BatchRow(OrganiseBatch Batch, string Title)
{
    public override string ToString() => Title;

    public string Detail => $"{Fmt.Files(Batch.MoveCount)} moved in {Batch.Root} · {Fmt.Relative(Batch.CreatedUtc)}";
}

public sealed class OrganiseViewModel : ObservableObject
{
    private readonly AppServices _services;

    public OrganiseViewModel(AppServices services)
    {
        _services = services;
        foreach (var rule in OrganisationRule.All)
        {
            Rules.Add(new RuleItem(rule));
        }

        SelectedRule = Rules[0];
        services.License.Changed += (_, _) => App.MainWindow.DispatcherQueue.TryEnqueue(() => OnPropertiesChanged(nameof(CanApply), nameof(IsLocked)));
    }

    public ObservableCollection<RuleItem> Rules { get; } = [];

    public ObservableCollection<MoveRow> Moves { get; } = [];

    public ObservableCollection<BatchRow> History { get; } = [];

    public RuleItem? SelectedRule
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                ClearPlan();
                OnPropertiesChanged(nameof(NeedsFolder), nameof(FolderText), nameof(CanPreview), nameof(IsStaleRule));
            }
        }
    }

    public string? ChosenFolder
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                ClearPlan();
                OnPropertiesChanged(nameof(FolderText), nameof(CanPreview));
            }
        }
    }

    public double StaleDays { get; set => SetProperty(ref field, value); } = 365;

    public bool IsStaleRule => SelectedRule?.Rule is StaleFilesRule;

    public bool NeedsFolder => SelectedRule?.Rule.Target == RuleTarget.ChosenFolder;

    public string FolderText => SelectedRule?.Rule.Target == RuleTarget.Downloads ? KnownFolders.Downloads : ChosenFolder ?? "No folder chosen";

    public bool CanPreview => !IsBusy && (SelectedRule?.Rule.Target == RuleTarget.Downloads || ChosenFolder is not null);

    public bool IsBusy { get; private set => SetProperty(ref field, value); }

    public OrganisationPlan? Plan { get; private set => SetProperty(ref field, value); }

    public bool HasPlan => Plan is not null;

    public bool HasMoves => Moves.Count > 0;

    public bool PlanIsEmpty => Plan is not null && Moves.Count == 0;

    public string PlanSummary { get; private set => SetProperty(ref field, value); } = string.Empty;

    public bool CanApply => HasMoves && !IsBusy && _services.License.IsAvailable(Feature.SmartOrganisation);

    public bool IsLocked => !_services.License.IsAvailable(Feature.SmartOrganisation);

    public bool HasHistory => History.Count > 0;

    public void LoadHistory()
    {
        History.Clear();
        try
        {
            foreach (var batch in _services.Organiser.GetHistory())
            {
                string title = OrganisationRule.All.FirstOrDefault(r => r.Id == batch.RuleId)?.Title ?? "Organisation";
                History.Add(new BatchRow(batch, title));
            }
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            Log.Error("organise-history", ex);
        }

        OnPropertyChanged(nameof(HasHistory));
    }

    public async Task ChooseFolderAsync()
    {
        var folder = await Shell.PickFolderAsync(_services.WindowHandle());
        if (folder is not null)
        {
            await UseFolderAsync(folder);
        }
    }

    /// <summary>Sets the folder for "chosen folder" rules, refusing protected locations.</summary>
    public async Task UseFolderAsync(string folder)
    {
        if (!PathSafety.TryNormalize(folder, out folder))
        {
            return;
        }

        if (_services.Protected.GetModificationBlockReason(folder) is { } reason)
        {
            await Dialogs.InfoAsync("Choose a different folder", reason + " Spaceful only organises folders that hold your own files.");
            return;
        }

        ChosenFolder = folder;
    }

    public async Task PreviewAsync()
    {
        if (SelectedRule is null || !CanPreview)
        {
            return;
        }

        string folder = SelectedRule.Rule.Target == RuleTarget.Downloads ? KnownFolders.Downloads : ChosenFolder!;
        if (!Directory.Exists(folder))
        {
            await Dialogs.InfoAsync("Folder not found", "That folder doesn't exist any more.");
            return;
        }

        if (SelectedRule.Rule is StaleFilesRule stale)
        {
            stale.Days = (int)Math.Clamp(StaleDays, 30, 3650);
        }

        IsBusy = true;
        OnPropertyChanged(nameof(CanPreview));
        try
        {
            var rule = SelectedRule.Rule;
            var plan = await Task.Run(() => rule.CreatePlan(folder, DateTime.UtcNow));
            SetPlan(plan);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            await Dialogs.InfoAsync("Couldn't read the folder", "Spaceful couldn't list the files in that folder. Check you have access to it.");
        }
        finally
        {
            IsBusy = false;
            OnPropertiesChanged(nameof(CanPreview), nameof(CanApply));
        }
    }

    public void SelectAll(bool include)
    {
        foreach (var move in Moves)
        {
            move.Include = include;
        }
    }

    public async Task ApplyAsync()
    {
        if (Plan is null)
        {
            return;
        }

        if (IsLocked)
        {
            await PremiumFlow.ShowUpgradeAsync(_services.License, "Applying organisation rules is part of Spaceful Premium. Previews are always free.");
            return;
        }

        var selected = Moves.Where(m => m.Include).Select(m => m.Move).ToList();
        if (selected.Count == 0)
        {
            return;
        }

        var folders = selected.Select(m => m.DestinationFolderName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string message = $"{Fmt.Files(selected.Count)} will be moved into {(folders.Count == 1 ? $"the “{folders[0]}” folder" : $"{folders.Count} folders")} inside {Plan.Root}. " +
                         "Nothing is deleted or overwritten, and you can undo this from Recent changes.";
        if (!await Dialogs.ConfirmAsync("Organise these files?", message, "Move files"))
        {
            return;
        }

        IsBusy = true;
        OnPropertiesChanged(nameof(CanApply), nameof(CanPreview));
        try
        {
            var result = await _services.Organiser.ApplyAsync(Plan, selected);
            ClearPlan();
            LoadHistory();
            await Dialogs.ReportAsync("moved", result.Moved, result.Failed);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            Log.Error("organise-apply", ex);
            await Dialogs.InfoAsync("Nothing was moved", "Spaceful couldn't start this change safely. Your files are untouched.");
        }
        finally
        {
            IsBusy = false;
            OnPropertiesChanged(nameof(CanApply), nameof(CanPreview));
        }
    }

    public async Task UndoAsync(BatchRow row)
    {
        if (!await Dialogs.ConfirmAsync("Undo this change?", $"Spaceful will move {Fmt.Files(row.Batch.MoveCount)} back to where they were in {row.Batch.Root}. Files that have since been moved, renamed or replaced are left alone.", "Undo"))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _services.Organiser.UndoAsync(row.Batch.Id);
            LoadHistory();
            if (result.Failed.Count == 0)
            {
                await Dialogs.InfoAsync("Change undone", $"{Fmt.Files(result.Restored)} {(result.Restored == 1 ? "is" : "are")} back where {(result.Restored == 1 ? "it was" : "they were")}.");
            }
            else
            {
                await Dialogs.ReportAsync("restored", result.Restored, result.Failed);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void SetPlan(OrganisationPlan plan)
    {
        Moves.Clear();
        foreach (var move in plan.Moves)
        {
            Moves.Add(new MoveRow(move));
        }

        Plan = plan;
        PlanSummary = plan.Moves.Count == 0
            ? "Nothing to organise — this folder is already tidy for this rule."
            : $"{Fmt.Files(plan.Moves.Count)} · {Fmt.Bytes(plan.TotalBytes)} would be moved";
        OnPropertiesChanged(nameof(HasPlan), nameof(HasMoves), nameof(PlanIsEmpty), nameof(CanApply));
    }

    private void ClearPlan()
    {
        Moves.Clear();
        Plan = null;
        PlanSummary = string.Empty;
        OnPropertiesChanged(nameof(HasPlan), nameof(HasMoves), nameof(PlanIsEmpty), nameof(CanApply));
    }
}
