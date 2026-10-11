namespace OetLearner.Api.Services.AiAssistant;

/// <summary>
/// The one-time opening message of a brand-new learner conversation (owner
/// directive, Sami candidate retest). It is written when the thread is created, so
/// it appears exactly once per conversation, survives reload and device changes,
/// and is never injected again when the learner closes and reopens the assistant.
///
/// <para>
/// It is stored under its own <see cref="Role"/> rather than <c>assistant</c> on
/// purpose: it is a scripted line, not a model answer, so it must not be replayed
/// to the model as history, and it must not count as an "uncited answer" in the
/// companion quality dashboards (which filter on <c>Role == "assistant"</c>).
/// </para>
/// </summary>
public static class SamiGreeting
{
    /// <summary>Message role under which the greeting is stored.</summary>
    public const string Role = "greeting";

    public const string Text =
        "Hello, my name is Sami, your OET AI Learning Companion. I’m here to help you with your study plan, "
        + "OET questions, your progress, and navigating your course. How can I help you today?";
}
