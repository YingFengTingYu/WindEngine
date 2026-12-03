# Chromium replay of the desktop CoreTests baseline

Run `./tests/WindEngine.Mod.Smoke/BrowserConformance/verify.ps1` after the regular Web smoke publish and fixed desktop conformance run. The replay serves the existing WASM over localhost. It reads each `passed` method from the default desktop journal, verifies its two guest DLLs against the report, and generates a fresh callback from a previously staged adapter carrying the published player's SDK identity.

The default desktop snapshot is `artifacts/mod-conformance-final/default/CoreTests`. Use `-ReferenceDirectory` for a different full default-profile snapshot and `-PublishedSite` for the matching Bootsharp site. Set `WIND_BROWSER_BINARY` to select a Chromium executable.

Results go to `artifacts/browser-coretests`. The summary records SHA-256 for CoreTests.dll, Common.dll and bootsharp.wasm. The journal records a verdict per method. Each batch starts a fresh Chromium profile. The runner records an active method if the browser exits or stalls, then resumes the remaining cases in another process. An interrupted run resumes its existing matching journal. A completed run with differences returns a failing exit code.

For a published site without `mods/leanclr-cases.json`, pass `-AdapterTemplate` with an already verified `Adapter.dll` carrying the same Mod SDK assembly reference and `leanclr.case` callback. The test reads its attribute and records the template hash.

For isolated confirmation, pass `-RetryJournal artifacts/browser-coretests/cases.jsonl -OutputDirectory artifacts/browser-coretests-recheck -Workers 1 -BatchSize 1`. This preserves the first results and runs only their differences.
