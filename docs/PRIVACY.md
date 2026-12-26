# Mubsir privacy policy

Mubsir is free and has no account and no server of its own. Nothing is sent to the people who make Mubsir.

## What leaves your PC, and only when you ask for something

You choose these services by giving Mubsir your own keys. Each one has its own privacy policy.

| Goes to | What | Why |
| --- | --- | --- |
| Fish Audio, or Google Gemini if you added that key | Your recorded voice. With Gemini, also the name of the app you're in and of the focused item. | To turn speech into text |
| Google Gemini, or Anthropic (Claude) if you added that key, or the service whose address you typed as the brain | Your request, and the screen or document text it needs. A screenshot, photo or page image only if cloud images are enabled and separately approved by physical key for that upload. When you ask about an earlier day, the saved chat lines for that day or with those words. | To answer and to act |
| Fish Audio | The Arabic sentences Mubsir says to you, unless you use the free Windows voice. English speech is made on your PC | To make the voice |

Hearing a request is off until you've agreed on first start. Private mode blocks new AI requests and transcription. It cannot undo a request that has already been sent. Audio is sent before text can be redacted, so never say passwords, API keys, verification codes or payment-card numbers to Mubsir.

If you type the address of another service as the brain, everything in the second row goes to that address instead, under that service's own policy. Mubsir only accepts an https address, or one on your own PC.

Google says it uses free Gemini requests to improve its products, and Fish Audio says the same of its free voice. Paid Gemini requests aren't used that way. Add paid keys if that matters to you.

## What stays on your PC

- Your keys, encrypted for your Windows account.
- Detected credentials, stored API keys, payment-card numbers and many verification codes are filtered out of AI-bound text. Filters and Windows accessibility metadata can miss sensitive content. Do not enter secrets into requests or approve a clipboard read when it contains private credentials.
- On recognized bank and payment pages, cloud processing is blocked. Detection is not exhaustive.
- Your saved chats, as files in `Documents\Mubsir\Chats`. Card numbers and codes are hidden first. New configurations encrypt saved chats for your Windows account by default. You can turn saving off or explicitly opt out of encryption. Previously saved plaintext chats are not automatically migrated. They leave the PC only when you ask about an earlier day, as the table says.
- The text of your books. The first time you ask which book holds some words, each book's text is kept compressed in `%LOCALAPPDATA%\Mubsir\book-text`, so the next search is quick. The local search cache is not uploaded wholesale. Excerpts used for cloud answers, opted-in descriptions, and cloud speech may be sent as described above.
- Operational logs contain metadata. Separate file-operation undo journals store paths, and saved chats and cached audio may contain content.

## Questions

Open an issue at https://github.com/dusk-futile/mubsir/issues.

## Books

If you opt in during setup, the first page of eligible books may be sent to your configured AI provider, so Mubsir can describe it and find it by subject. Short files, and anything that looks like a bill, statement or ID, are skipped. Book audio you've heard is saved in `%LOCALAPPDATA%\Mubsir`, up to 500 MB, so hearing it again is free. Private mode saves none.

Cloud image analysis is off by default. If enabled, Mubsir checks the exact image with local OCR and requires a physical-key confirmation for each upload. Images can still reveal information the OCR misses, so approve only when safe.
