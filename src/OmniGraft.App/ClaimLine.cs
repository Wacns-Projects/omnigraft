using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>Something an agent says it did, and what its commands show of that. It never says that it is true.</summary>
internal sealed record ClaimLine(ClaimKind Kind, ClaimState State, StepPlace Place)
{
    public static IReadOnlyList<ClaimLine> Of(ChatText text) => AgentClaims.Of(text).Select(c => new ClaimLine(c.Kind, c.State, c.Step.Place)).ToList();

    public static string About => Phrase.Of("Compares its last reply with the commands since your last message. OmniGraft can’t tell whether it is true.");
    public string Said => Kind switch
    {
        ClaimKind.Tests => Phrase.Of("Tests pass", "what an agent says"), ClaimKind.Build => Phrase.Of("The build works", "what an agent says"),
        ClaimKind.Commit => Phrase.Of("Changes are committed", "what an agent says"), _ => Phrase.Of("Changes are pushed", "what an agent says"),
    };
    public string Found => State switch { ClaimState.NotSeen => Phrase.Of("Not seen in the commands"), ClaimState.Failed => Phrase.Of("Failed", "a command"), _ => Phrase.Of("Ran", "a command") };
    public string Line => $"{Said}: {Found}";
    public string Spoken => State == ClaimState.NotSeen ? Phrase.Of($"{Line}. Show the reply") : Phrase.Of($"{Line}. Show the command");
    public override string ToString() => Line;
}
