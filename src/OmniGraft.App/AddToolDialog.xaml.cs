using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Adds a connected tool, a skill, a command, a helper agent or instructions to an account.</summary>
internal partial class AddToolDialog : Window
{
    private sealed record Choice(string Name, ToolKind Kind, bool IsFolder = false) { public override string ToString() => Name; }

    private readonly ToolsModel model;
    private string? folder;
    private bool busy;

    /// Replaced by tests, which can't answer Windows' own dialog.
    internal Func<string?> AskFolder { get; set; } = () => new Microsoft.Win32.OpenFolderDialog { Title = Phrase.Of("Choose the folder of the skill") } is var dialog && dialog.ShowDialog() == true ? dialog.FolderName : null;

    public AddToolDialog(Window? owner, ToolsModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(540 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        KindBox.ItemsSource = new Choice[]
        {
            new(Phrase.Of("Connected tool (MCP server)"), ToolKind.Server), new(Phrase.Of("Skill from a folder"), ToolKind.Skill, IsFolder: true), new(Phrase.Of("New skill"), ToolKind.Skill),
            new(Phrase.Of("New command or prompt"), ToolKind.Command), new(Phrase.Of("New helper agent"), ToolKind.Agent), new(Phrase.Of("Instructions for every task"), ToolKind.Instructions),
        }.Where(c => model.Receivers(c.Kind).Count > 0).ToList();
        KindBox.SelectedIndex = 0;
    }

    private Choice? Chosen => KindBox.SelectedItem as Choice;

    private void KindChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Chosen is not { } its) return;
        var was = ToBox.SelectedItem;
        var those = model.Receivers(its.Kind);
        ToBox.ItemsSource = those;
        ToBox.SelectedItem = those.FirstOrDefault(r => r == was) ?? those.FirstOrDefault(r => Figures.KeyOf(r.Account) == model.Account) ?? those.FirstOrDefault();
        static Visibility If(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
        var isNew = !its.IsFolder && its.Kind is (ToolKind.Skill or ToolKind.Command or ToolKind.Agent);
        (ServerPart.Visibility, KeysPart.Visibility) = (If(its.Kind == ToolKind.Server), If(its.Kind == ToolKind.Server));
        (FolderPart.Visibility, WhatPart.Visibility, GuideNote.Visibility) = (If(its.IsFolder), If(isNew), If(its.Kind == ToolKind.Instructions));
        NamePart.Visibility = If(isNew || its.Kind == ToolKind.Server);
        Status.Text = "";
        Refresh();
    }

    private void Changed(object sender, RoutedEventArgs e) => Refresh();
    private void Refresh()
    {
        Accept.IsEnabled = !busy && ToBox.SelectedItem is not null && Chosen is { } its && (its.IsFolder ? folder is not null : its.Kind switch
        {
            ToolKind.Server => CommandBox.Text.Trim().Length > 0,
            ToolKind.Instructions => true,
            _ => NameBox.Text.Trim().Length > 0 && WhatBox.Text.Trim().Length > 0,
        });
        KindBox.IsEnabled = ToBox.IsEnabled = !busy;
    }

    private void ChooseFolder(object sender, RoutedEventArgs e)
    {
        if (AskFolder() is not { } its) return;
        folder = its;
        FolderText.Text = HiddenNames.Folder(its);
        Refresh();
    }

    private async void AddClick(object sender, RoutedEventArgs e) => await AddAsync();
    internal async Task AddAsync()
    {
        if (busy || Chosen is not { } its || ToBox.SelectedItem is not AccountRow to) return;
        busy = true;
        Refresh();
        var (answer, worked) = await model.AddAsync(to, its.Kind, NameBox.Text, its.Kind == ToolKind.Server ? CommandBox.Text : WhatBox.Text, KeysBox.Text, its.IsFolder ? folder : null);
        busy = false;
        if (worked)
        {
            foreach (var box in new[] { CommandBox, NameBox, WhatBox, KeysBox }) box.Text = "";
            (folder, FolderText.Text) = (null, "");
        }
        Status.Text = answer;
        Refresh();
        MainWindow.Announce(Status);
        if (worked) CloseButton.Focus();
    }
}
