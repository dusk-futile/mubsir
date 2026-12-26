using Mubsir.Core.Agent;
using Mubsir.Core.Common;
using Mubsir.Core.Policy;
using Windows.Storage.Streams;

namespace Mubsir.App.Brain;

/// <summary>Cloud image analysis is opt-in, screened locally and approved separately for each image.</summary>
internal sealed class ImageUploadApproval(SettingsProvider settings, SecretStore secrets, UiaScreenReader? screen, Confirmer confirmer)
{
    public async Task<bool> ApproveAsync(byte[] jpeg, Lang lang, CancellationToken ct)
    {
        if (!Enabled || screen is null || !screen.Ocr.IsAvailable)
        {
            return false;
        }

        // Check the actual current desktop, not the model's earlier screen snapshot.
        var before = screen.GetForeground();
        if (before.Hwnd == 0 || before.IsElevated)
        {
            return false;
        }

        var (context, _) = await screen.CaptureContextAsync(ReadScope.Window, ct).ConfigureAwait(false);
        if (context.Root is null || context.IsElevated || (context.IsBrowser && string.IsNullOrEmpty(context.Domain))
            || SensitiveDetector.Evaluate(context, settings.Settings.BankDomains).Sensitive
            || screen.GetForeground().Hwnd != before.Hwnd)
        {
            return false;
        }

        // Inspect the exact bytes being considered for upload. If OCR identifies credentials, never send.
        // OCR is imperfect; physical confirmation is still mandatory even when nothing was recognized.
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(jpeg);
            await writer.StoreAsync().AsTask(ct).ConfigureAwait(false);
            writer.DetachStream();
        }
        stream.Seek(0);
        using var bitmap = await ImageCodec.DecodeAsync(stream, OcrService.MaxImageDimension, ct).ConfigureAwait(false);
        string? recognized = await screen.Ocr.RecognizeAsync(bitmap, ct).ConfigureAwait(false);
        if (recognized is not null &&
            (secrets.RedactForCloud(recognized) != recognized || Redactor.Redact(recognized) != recognized))
        {
            return false;
        }
        if (!Enabled || screen.GetForeground().Hwnd != before.Hwnd)
        {
            return false;
        }

        string prompt = lang == Lang.Arabic
            ? "الصورة قد تحتوي على معلومات خاصة لم يكتشفها فحص النص. سيتم إرسالها إلى مزود الذكاء الاصطناعي. وافق فقط إذا كنت متأكدًا أنها آمنة للمشاركة."
            : "This image may contain private information the local text check missed. It will be sent to your configured AI provider. Approve only if you are sure it is safe to share.";
        ConfirmOutcome result = await confirmer.ConfirmByKeyAsync(prompt, ct).ConfigureAwait(false);
        return result == ConfirmOutcome.Accepted && Enabled && screen.GetForeground().Hwnd == before.Hwnd;
    }

    private bool Enabled
    {
        get
        {
            var s = settings.Settings;
            return s.AllowCloudImages && !s.PrivateMode && !s.MubsirPaused && settings.Profile.CloudConsentGiven;
        }
    }
}
