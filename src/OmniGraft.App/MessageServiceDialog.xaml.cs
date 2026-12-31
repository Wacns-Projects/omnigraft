using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Sets up where limit notifications are sent, and shows what that is. A saved topic, token or webhook is never shown again.</summary>
internal partial class MessageServiceDialog : Window
{
    private readonly MainModel model;
    /// What is saved now and can be read. It stays when nothing else is typed, for its own service and server.
    private MessageTarget? saved;
    /// Something is saved that can't be read, as after the undo of a restore.
    private bool isLost;
    private bool sending;

    public MessageServiceDialog(Window? owner, MainModel model)
    {
        this.model = model;
        InitializeComponent();
        Languages.Dress(this);
        Owner = owner;
        Root.LayoutTransform = new ScaleTransform(TextSize.Scale, TextSize.Scale);
        Width = Math.Min(560 * TextSize.Scale, SystemParameters.WorkArea.Width);
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeChanged += (_, _) => OnScreen.Keep(this);
        var its = model.Settings;
        saved = model.SavedMessages;
        isLost = its.MessageSecret.Length > 0 && saved is null;
        (Switch.IsChecked, AgentSwitch.IsChecked) = (its.SendsMessages, its.MessagesAgents);
        (ServerBox.Text, ChatBox.Text) = (its.MessageServer.Length > 0 && its.MessageService == MessageService.Ntfy ? its.MessageServer : MessageTarget.UsualServer, its.MessageChat);
        ServiceBox.SelectedValue = its.MessageService;
        (ExampleTitle.Text, ExampleText.Text) = model.MessageExample;
        AutomationProperties.SetName(ExampleTitle, ExampleTitle.Text);
        // What was typed stays under a cover.
        Closing += (_, e) => e.Cancel |= Covered.IsHiding(this) && SecretBox.Password.Length > 0;
        Loaded += (_, _) => Switch.Focus();
    }

    private MessageService Service => ServiceBox.SelectedValue is MessageService its ? its : MessageService.Ntfy;
    /// It counts for the service it was saved for only.
    private bool Keeps => saved is not null && saved.Service == Service;

    private void ServiceChosen(object sender, SelectionChangedEventArgs e)
    {
        ServerLine.Visibility = Service == MessageService.Ntfy ? Visibility.Visible : Visibility.Collapsed;
        ChatLine.Visibility = Service == MessageService.Telegram ? Visibility.Visible : Visibility.Collapsed;
        // One of another service is of no use here.
        SecretBox.Clear();
        (SecretLine.Text, SecretLine.Note) = Service switch
        {
            MessageService.Telegram => (Phrase.Of("Token of the _bot"), Phrase.Of("BotFather in Telegram makes a bot of your own and gives you its token")),
            MessageService.Discord => (Phrase.Of("Address of the _webhook"), Phrase.Of("In Discord: Edit channel, Integrations, Webhooks, Copy webhook URL")),
            MessageService.Slack => (Phrase.Of("Address of the _webhook"), Phrase.Of("In Slack: an app of your own with an incoming webhook for one channel")),
            MessageService.Web => (Phrase.Of("Address of the _webhook"), Phrase.Of("It gets a POST with JSON: source, event (limit, agent or test), title, text and time")),
            _ => (Phrase.Of("_Topic"), Phrase.Of("Make up one that nobody guesses, and follow it in the ntfy app. Whoever knows it can read along")),
        };
        ShowSaved();
        Typed(sender, e);
    }

    private void ShowSaved()
    {
        SavedNote.Text = isLost ? model.Settings.MessageService == Service ? MainModel.MessagesUnreadable : ""
            : Keeps ? Phrase.Of("One is saved, and isn’t shown. Leave the box empty to keep it.") : Phrase.Of("It is encrypted for your Windows account, and is in no backup.");
        SavedNote.Visibility = SavedNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        RemoveButton.Visibility = saved is not null || isLost ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Typed(object sender, RoutedEventArgs e)
    {
        if (State is null) return;
        foreach (var problem in new[] { ServerProblem, ChatProblem, SecretProblem, State }) problem.Visibility = Visibility.Collapsed;
        Destination.Text = MessageTarget.HostOf(Service, Service == MessageService.Web && SecretBox.Password.Length == 0 && Keeps ? saved!.Server : ServerBox.Text, Service == MessageService.Web && SecretBox.Password.Length == 0 && Keeps ? saved!.Secret : SecretBox.Password) is { Length: > 0 } host ? Phrase.Of($"It goes to {host}, and looks like this:") : Phrase.Of("It looks like this:");
    }

    private void Remove(object sender, RoutedEventArgs e)
    {
        (saved, isLost) = (null, false);
        Switch.IsChecked = false;
        ShowSaved();
        // The button is gone.
        SecretBox.Focus();
    }

    /// What is typed, with the saved secret where none is. Null after saying what is wrong.
    private MessageTarget? Read()
    {
        var typed = SecretBox.Password.Trim();
        if (typed.Length == 0 && Keeps)
        {
            var (kept, at, wrong) = MessageTarget.Read(Service, ServerBox.Text, ChatBox.Text, saved!.Secret);
            // As with a proxy: a saved secret never goes to another server than the one it was typed for.
            if (kept is not null && kept.Server != saved.Server) { Fail(MessagePart.Secret, Phrase.Of("The saved topic is only for the server from before. Type it again.")); return null; }
            if (kept is null) Fail(at, wrong);
            return kept;
        }
        var (its, part, problem) = MessageTarget.Read(Service, ServerBox.Text, ChatBox.Text, typed);
        if (its is null) Fail(part, problem);
        return its;
    }

    private async void Test(object sender, RoutedEventArgs e)
    {
        if (sending || Read() is not { } target) return;
        sending = true;
        try
        {
            Say(Phrase.Of("Sending…"));
            Say(await model.TestMessagesAsync(target));
        }
        finally { sending = false; }
    }

    private void Say(string text)
    {
        (State.Text, State.Visibility) = (text, text.Length > 0 ? Visibility.Visible : Visibility.Collapsed);
        UpdateLayout();
        State.BringIntoView();
        MainWindow.Announce(State);
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        // Turned off without anything to keep.
        if (Switch.IsChecked != true && SecretBox.Password.Trim().Length == 0 && !Keeps) { if (!isLost || model.Settings.SendsMessages) model.SaveMessages(false, saved, AgentSwitch.IsChecked == true); Close(); return; }
        if (Read() is not { } target) return;
        model.SaveMessages(Switch.IsChecked == true, target, AgentSwitch.IsChecked == true);
        Close();
    }

    private void Fail(MessagePart part, string problem)
    {
        var (place, box) = part switch { MessagePart.Server => (ServerProblem, (Control)ServerBox), MessagePart.Chat => (ChatProblem, ChatBox), _ => (SecretProblem, SecretBox) };
        (place.Text, place.Visibility) = (problem, Visibility.Visible);
        UpdateLayout();
        box.Focus();
        place.BringIntoView();
        MainWindow.Announce(place);
    }

    /// For pictures. Nothing in it is real.
    internal static MessageServiceDialog Example(MainModel model, string view)
    {
        if (view == "alert-service-saved") model.SaveMessages(true, MessageTarget.Read(MessageService.Ntfy, "", "", "made-up-topic").Its);
        var dialog = new MessageServiceDialog(null, model);
        if (view == "alert-service-telegram") dialog.ServiceBox.SelectedValue = MessageService.Telegram;
        if (view == "alert-service-wrong")
        {
            dialog.ServiceBox.SelectedValue = MessageService.Discord;
            dialog.SecretBox.Password = "https://example.com/hook";
            dialog.ContentRendered += (_, _) => dialog.Save(dialog, new());
        }
        if (view == "alert-service-tested") dialog.ContentRendered += (_, _) => { dialog.SecretBox.Password = "made-up-topic"; dialog.Test(dialog, new()); };
        return dialog;
    }
}
