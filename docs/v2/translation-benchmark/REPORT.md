# Cam Lab offline Bengali → English: benchmark, not a release

**Decision: do not ship or present this model as document translation.** Cold-offline browser inference works, but the model changed real document fields in fabricated test sentences, omitted required content, and did not reliably retain literal placeholders. There is no app change, feature flag, packaging change, user upload, or deployment.

## Reproducibility and measured costs

- Cam Lab audit point: `25140b60e011b0150f8672834272d21f3e217921`. The existing Web OCR translation button is a static word-meaning helper and summary, not a translation model.
- [Official Helsinki-NLP OPUS Bengali→English card](https://huggingface.co/Helsinki-NLP/opus-mt-bn-en) identifies Apache-2.0, Marian and SentencePiece, and reports a Tatoeba benchmark; its generic benchmark is not document fidelity evidence.
- [Fintutto quantized ONNX conversion at exact commit](https://huggingface.co/fintutto/opus-mt-bn-en/tree/48aa28b71a66432f5224021cefd2c0742c3b2a40), also labelled Apache-2.0. Verified encoder/decoder against the revision's LFS SHA-256 and all four small model JSONs against that revision's Git blob OIDs. This was publicly downloaded model data, not the hosted translation inference service.
- Browser runtime: [Transformers.js 3.0.2](https://registry.npmjs.org/@huggingface/transformers/3.0.2), npm tarball SHA-512 integrity checked; actual tested browser JS and both WASM assets are pinned via `SHA256SUMS`. ORT version `1.21.0-dev.20241024-d9ca84ef96`, JSEP files; the non-JSEP WASM attempt could not initialize the embedded browser runtime. Used one WASM thread on Chromium with cache prepared from local files, then transport offline and a cold reload. Local-only model mode, no remote fallback.
- Minimum tested assets: **173,924,143 bytes (165.87 MiB)**, excluding the small test shell and browser cache overhead. Encoder and decoder account for **144,550,293 bytes**.
- One measured ready time: **3.68 s** from a cold offline reload after caching. Nine synthetic snippets each at requested beam settings 1 and 4, 18 generations; **167–552 ms** per short snippet. Browser-process aggregate RSS by Linux PID: **483 MiB before model start, 1,224 MiB ready**, largest sampled between completed generations **1,231 MiB**. These RSS sums include Chrome and shared regions (not unique RAM, not a peak); no low-memory phone or cross-browser testing.
- Chrome blocked all outbound requests. After going offline, there were zero attempts to pass through the network route; service worker served only cached pinned assets. There were no real documents or user data.

## Fidelity observations

Both requested beam settings returned the same output on this small set.

| Synthetic input subject | Actual model result | Why it matters |
| --- | --- | --- |
| Regular-employee certification | “The conviction is that he is a regular employee.” | Certification wording was altered. |
| Unpaid invoice | “The launch wasn't paid.” | The invoice was mistranslated. |
| Cash receipt with Bengali digits | “Rashid No. 0012, 12,500 cash accepted.” | Digits and leading zeros survived in this case, but receipt label became a name-like word and currency was omitted. |
| Date of birth | “Birth date: 07/04/2005.” | Date correctly preserved here. |
| Applicant and father's names | “The application name: Rady Noor.” | Father omitted and applicant name altered. |
| Application ID and BDT amount | “The application number CL-004x, as much as BDT12 very few.50.” | Both exact ID and amount corrupted. |
| Sentinels `ZXQA0012` and `ZXQA12500` | “The receipt number ZXQA0012.” | Second marker dropped. |
| Sentinels `[LITERAL_A]` and `[LITERAL_B]` | “No description number [LIar 1].” | Markers corrupted or dropped. |
| Written-permission restriction | “The copy is not allowed without the written permission.” | Negation survived, but the authority granting permission was omitted. |

A strict exact-token guard would refuse the failed ID, amount and sentinel cases. It cannot validate roles, omissions, legal meaning or negation, so it is not sufficient to ship this candidate even as an automatic draft generator. A future opt-in experiment needs a stronger document-domain model and a reviewed bilingual acceptance corpus with literal validation and source/target comparison. Keep OCR text intact and avoid overwriting any document. No claim about other models or other languages.

## Rerun (research-only)

Prepare the assets listed in `SHA256SUMS` under this folder, pinning both model commit and runtime versions above. For `models/fintutto/opus-mt-bn-en/` files use `https://huggingface.co/fintutto/opus-mt-bn-en/resolve/48aa28b71a66432f5224021cefd2c0742c3b2a40/{filename}`. Extract `package/dist/transformers.min.js` from the exact Transformers.js npm release and save it as `transformers.min.mjs`; fetch the JSEP WASM pair from the exact pinned ORT npm package. Verify `sha256sum -c SHA256SUMS`. The large assets are not part of this handoff. With Playwright installed, serve this folder with `python3 -m http.server 48201 --bind 127.0.0.1` and run `CHROME=/path/to/chromium node probe.cjs`. `probe-output.json` is the observed run.
