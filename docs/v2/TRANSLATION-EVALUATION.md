# Offline translation: model short list and acceptance contract

This is a Phase 4 research result, not an implemented Translate feature.
Cam Lab must not label glossary substitutions as machine translation.
Never send OCR text or document images to model servers. Network access
may be used only for a deliberate first download of optional model files.

## Primary-source comparison

| Candidate | Source evidence | Why it is or is not a first choice |
| --- | --- | --- |
| Helsinki-NLP Marian OPUS English→Indic and Indic→English | [en-inc model card](https://huggingface.co/Helsinki-NLP/opus-mt-en-inc), [inc-en model card](https://huggingface.co/Helsinki-NLP/opus-mt-inc-en). Bengali (ben) is listed, Apache-2.0 in both cards. Unquantized upstream weights at revisions `27e9217e4acb5d504f27e59d753e4c0c9939a03e` and `b237db6975a3f7973fb149adc7166bfa30f8f224` are 305,436,477 and 305,537,025 bytes respectively, before tokenizers. | First prototype shortlist: pair-specific packs, multiple Indic languages through the same two directions, no gated account in metadata. Convert from verified upstream weights rather than assuming a third-party artifact is trustworthy. A portable quantized ONNX encoder/decoder/runtime and both tokenizers still need to be built and measured. |
| Helsinki-NLP Marian Bengali→English | [bn-en model card](https://huggingface.co/Helsinki-NLP/opus-mt-bn-en). Apache-2.0; its upstream weights at `098d427088fba65d683639e91742c783cc7c1434` are 309,206,001 bytes. | Useful one-direction quality comparator; not an English→Bengali or multilingual product by itself. |
| AI4Bharat IndicTrans2 distilled | [upstream](https://github.com/AI4Bharat/IndicTrans2), [Indic→English weights](https://huggingface.co/ai4bharat/indictrans2-indic-en-dist-200M), [English→Indic weights](https://huggingface.co/ai4bharat/indictrans2-en-indic-dist-200M). Both cards report MIT; the pinned weight payloads are approximately 913 MB and 1,098 MB before conversion, and the repository metadata marks access gated. | Prefer for a licensed quality comparison only if authorized access and redistribution terms are verified. It is too large unquantized for the default app. Do not treat an Apache/MIT code license alone as approval of all bundled assets. |
| Google ML Kit on-device Android translation | [Android runtime and download behavior](https://developers.google.com/ml-kit/language/translation/android), [language list](https://developers.google.com/ml-kit/language/translation/translation-language-support) includes Bengali and English. The Android documentation reports roughly 30 MB per language model. | Practical Android-only size comparator, not a shared distributable engine for this Web/WinForms design. Do not introduce it as the required architecture without reviewing dependency and redistribution terms. |

No translation weights were downloaded into the repository. Licenses,
upstream revisions, actual converted file hashes, tokenizer licenses, conversion
commands and third-party notices must be recorded in a release pack manifest.
No arbitrary model code or pickle should be executed by the app or distributed.

## Prototype and release gates

1. Convert source checkpoints with pinned offline tooling. Compare FP32 and
   int8 candidate quality first; preserve source and converted hashes.
2. Measure package size, disconnected cold start, peak memory and per-line
   latency on low-memory Android, Chromium WASM, and Windows CPU. Measure
   repeated runs; browser memory can exceed the on-disk model size. Do not
   approve a default download before measurements.
3. Use bilingual form, notice, table, and mixed-script document fixtures
   with human reference translations. Add cases for OCR uncertainty and
   explicit “not”, dates, prices, units, decimals and mixed script digits.
   One good sample or BLEU score alone does not justify claiming parity.
4. Source OCR, translated text, and document coordinates stay separate.
   Show original and suggested translation together. Never replace the
   source page. Keep reference numbers, IDs, dates, amounts and protected
   identity fields literal, or decline the affected segment with an
   explanation. Do not guess missing OCR text.
5. Missing/offline-unprovisioned language packs, unsupported pairs, and
   insufficient memory must be visibly unavailable; no glossary or remote
   substitution. Prove disconnected browser and native runs and no outward
   document traffic in tests.

## Android readiness follow-up: not released

The candidate uses API 24+, which meets the documented API 23 minimum for
[the Android on-device SDK](https://developers.google.com/ml-kit/language/translation/android).
Google documents `com.google.mlkit:translate:17.0.3`, Bengali (`bn`) and English
(`en`), and estimated 30 MB per downloaded language model. This proves documented
support, not working inference or model size on the target phone. The checkout
does not include that SDK or a model, and the verification machine has SDK
stubs/build tools only, without ADB, an emulator/system image, or a handset.
No inference, model download size or latency, decoded output quality, APK
delta from adding the SDK, or network trace has been measured.

The [ML Kit privacy terms](https://developers.google.com/ml-kit/terms) distinguish
local input/output processing from SDK metrics and infrastructure traffic.
The [Android disclosure guide](https://developers.google.com/ml-kit/android-data-disclosure)
lists source/target languages as diagnostics, plus Firebase Remote Config
and Installations for Translate. If the release design allows network traffic
only for explicit model installation, treat this SDK as a comparator, not the
default: do not promise zero network on the basis of local inference alone.
[On-device translation terms](https://developers.google.com/ml-kit/language/translation/translation-terms)
incorporate applicable [Google attribution rules](https://docs.cloud.google.com/translate/attribution)
for the action, displayed results, and app help/disclosures. Do not extract
or redistribute its managed models as open weights.

Before suggesting release, prepare an isolated QA build: expose a separate setup
action with language pair and size disclosure; download on explicit approval
only, check downloaded model state separately, and never download from OCR or
Translate. Use a visible missing-model state, explicit `bn → en` and
`en → bn` selection, and isolated preview result. After setup restart with
network connections blocked, compare original OCR text and stored/exported
bytes before and after success or failure, log cold start, elapsed time and
memory, then repeat with the model missing. Compare SDK traffic with an
unchanged baseline both during and after setup, without real-document data.

Synthetic fixture examples for both directions:
- “ফি ১২.৫০ টাকা; এটি পরিশোধ করবেন না।” / “Fee: ১২.৫০ taka; do not pay it.” Preserve the amount verbatim and retain negation.
- “Bring the receipt on 2030-04-12.” / “২০৩০ সালের ১২ এপ্রিল রসিদ আনুন।” Treat the original date token as protected, not a reformatted match.
- “Reference DEMO-5X stays unchanged.” / “রেফারেন্স DEMO-5X অপরিবর্তিত থাকবে।” Protected reference must remain literal.
- Uncertain OCR (“রসিদ [অস্পষ্ট]”) must stay source-only or be flagged as uncertain.

The legacy Android button named “Translate” only reformatted whitespace and
appended explanatory text to the editable OCR field. It is now a line-format
preview with explicit copy; it never replaces the OCR field, and no translation
button or result is presented until a real route passes the gates.

## Measured Web prototype: candidate excluded

[Reproducible cold-offline benchmark](translation-benchmark/REPORT.md): real quantized Bengali→English inference ran with no network transport after provisioning. The candidate altered IDs and payment amounts and omitted or altered names in synthetic administrative sentences, so it was not integrated. Neither an experimental translation control nor the benchmark runtime/weights are included in the app shell. The existing Web vocabulary lookup displays separately, never changes OCR text and is labeled as a glossary, not machine translation.
