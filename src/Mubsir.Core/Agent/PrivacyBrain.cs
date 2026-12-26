using System.Runtime.CompilerServices;
using Mubsir.Core.Common;

namespace Mubsir.Core.Agent;

/// <summary>One outbound boundary shared by every configured brain, including nested vision calls.</summary>
public sealed class PrivacyBrain(
    IBrain inner,
    Func<bool> cloudAllowed,
    Func<string, string> redact,
    Func<byte[], Lang, CancellationToken, Task<bool>> approveImage) : IBrain
{
    public IBrainSession StartSession(BrainSessionOptions options) =>
        new Session(inner, options, cloudAllowed, redact, approveImage);

    private sealed class Session(
        IBrain inner,
        BrainSessionOptions options,
        Func<bool> cloudAllowed,
        Func<string, string> redact,
        Func<byte[], Lang, CancellationToken, Task<bool>> approveImage) : IBrainSession
    {
        private IBrainSession? _session;

        public async IAsyncEnumerable<BrainEvent> SendAsync(BrainInput input, [EnumeratorCancellation] CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (!cloudAllowed())
            {
                yield return new BrainFailed(BrainErrorKind.Refusal, "cloud_consent_required");
                yield break;
            }

            // Copy the image before approval, so the exact approved bytes are what may be sent.
            if (input is UserTurn { JpegImage: { Length: > 0 } image } user)
            {
                byte[] snapshot = image.ToArray();
                if (!await approveImage(snapshot, options.Lang, ct).ConfigureAwait(false) || !cloudAllowed())
                {
                    yield return new BrainFailed(BrainErrorKind.Refusal, "image_consent_required");
                    yield break;
                }
                input = user with { JpegImage = snapshot };
            }

            BrainInput safe = input switch
            {
                UserTurn turn => turn with
                {
                    Text = redact(turn.Text),
                    ScreenContextText = turn.ScreenContextText is { } text ? redact(text) : null,
                },
                ToolResults results => new ToolResults(results.Results.Select(result => result with { Content = redact(result.Content) }).ToArray()),
                _ => throw new ArgumentOutOfRangeException(nameof(input)),
            };

            ct.ThrowIfCancellationRequested();
            if (!cloudAllowed())
            {
                yield return new BrainFailed(BrainErrorKind.Refusal, "cloud_consent_required");
                yield break;
            }

            _session ??= inner.StartSession(options with
            {
                SystemPrompt = redact(options.SystemPrompt),
                ProfileBlock = redact(options.ProfileBlock),
            });

            await foreach (BrainEvent ev in _session.SendAsync(safe, ct).WithCancellation(ct).ConfigureAwait(false))
            {
                if (!cloudAllowed())
                {
                    yield return new BrainFailed(BrainErrorKind.Refusal, "cloud_consent_withdrawn");
                    yield break;
                }
                yield return ev;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_session is not null)
            {
                await _session.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
