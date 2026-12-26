# Security

Mubsir can work the whole PC for someone who can't see it, so security problems matter more than usual.

## Reporting

Please report security problems privately through
[GitHub's private vulnerability reporting](https://github.com/dusk-futile/mubsir/security/advisories/new),
not in a public issue.

Especially welcome: a way to make Mubsir act without the user asking, to skip a confirmation, to send a
password, card number or one-time code anywhere, to read keys, or to run a script.

## Security boundaries

- API keys are stored using Windows DPAPI for the signed-in account, not in the source or release archive. A process running as the same Windows user may still access local secrets.
- All configured AI backends use a shared outbound text filter for known stored keys, recognized service tokens, labelled credentials, and certain financial or verification data. Detection is best effort; it cannot recognize every arbitrary password or private message. Raw voice must go to the configured transcription provider before it can be filtered as text. Never dictate or paste secrets into a request.
- Cloud image analysis is disabled by default. If enabled in settings, each image must pass a local OCR/sensitive-window check and receive physical-key approval before upload. OCR cannot reliably detect every sensitive pixel; do not approve private images. Local screen readers and OCR remain available without uploading images.
- Clipboard reads require explicit physical-key approval before content may be returned to the model. Clipboard data is still sensitive; do not approve when it holds passwords.
- The agent may issue only one validated keyboard chord per tool call. Unverified model-generated screen coordinates are not executable; use accessible controls or a manual handoff. Financial, deletion, installation and other classified high-risk actions use physical-key confirmation, and recognized banking contexts block cloud processing. These are safeguards, not a formal proof against arbitrary application behavior.
- A shared cloud-consent boundary rejects new model calls when private mode is enabled or consent is withdrawn. Already transmitted data cannot be recalled.
- New saved chats default to DPAPI encryption. Older plaintext files and explicit settings are not rewritten. Operational logs record metadata; undo journals and saved conversations are separate local data.
- The release pipeline is configured to produce signed build-provenance attestations and ZIP checksums. The executable itself still requires an Authenticode certificate for Windows publisher signing.

## Deployment

Do not treat a source review or a successful build as a guarantee of security. Test keyboard handoff, cloud consent, clipboard and OCR using harmless synthetic data on Windows before broader deployment. Report issues privately; never post raw secrets, screenshots containing personal information or crash dumps in public issues.
