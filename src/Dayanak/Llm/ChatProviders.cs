using Dayanak.Options;

namespace Dayanak.Llm;

/// <summary>The providers this installation has credentials for. A question may pick one; otherwise the default answers.</summary>
public sealed class ChatProviders(IReadOnlyList<IChatProvider> available, ChatProviderKind defaultKind)
{
    public IReadOnlyList<IChatProvider> Available => available;
    public IChatProvider Default => Find(defaultKind)
        ?? throw new InvalidOperationException($"Default chat provider {defaultKind} is not configured (missing API key?).");

    public IChatProvider? Find(ChatProviderKind kind) => available.FirstOrDefault(p => p.Kind == kind);
}
