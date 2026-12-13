using System.Collections.ObjectModel;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Branchy.ViewModels;

/// <summary>
/// The commands that changed the open repository since it was opened, newest first.
/// </summary>
public sealed partial class CommandLogViewModel : ObservableObject, IDisposable
{
    /// <summary>
    /// The most commands the log keeps.
    /// </summary>
    public const int MaxEntries = 200;

    private readonly Repository _repository;

    public CommandLogViewModel(Repository repository)
    {
        _repository = repository;
        repository.CommandLogged += OnCommandLogged;
    }

    public ObservableCollection<CommandLogEntryViewModel> Entries { get; } = [];

    [ObservableProperty]
    public partial CommandLogEntryViewModel? SelectedEntry { get; set; }

    public void Dispose() => _repository.CommandLogged -= OnCommandLogged;

    private void OnCommandLogged(GitCommandRecord record)
    {
        Entries.Insert(0, new CommandLogEntryViewModel(record));
        if (Entries.Count > MaxEntries)
        {
            Entries.RemoveAt(Entries.Count - 1);
        }
    }
}
