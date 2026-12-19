#!/bin/bash
# NativeAOT simulator smoke test. Pass the UDID if more than one simulator is booted.
set -euo pipefail
simulator=${1:-booted}
project="$(cd "$(dirname "$0")" && pwd)"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

# The iOS SDK's Publish target only accepts device RIDs. Build the simulator's native
# executable, then stage the linker output with the SDK-generated application resources.
dotnet build "$project" -c Release -r iossimulator-arm64 --artifacts-path "$work" \
    -p:WindEngineAppleTarget=net10.0-ios -p:WindEngineTestAot=true -p:_IsPublishing=true
relative=RenderEffectBlend/release_iossimulator-arm64
app="$work/bin/$relative/RenderEffectBlend.app"
native="$work/obj/$relative/nativelibraries"
cp "$native/RenderEffectBlend" "$native/"*.dylib "$app/"
for library in "$app/"*.dylib; do
    codesign --force --sign - "$library"
done
codesign --force --sign - "$app"
xcrun simctl install "$simulator" "$app"

run_probe() {
    xcrun simctl launch --console "$simulator" \
        org.windengine.tests.rendereffectblend -app-arg=Metal "$@" 2>&1 | tee "$work/run.log"
    if grep -Ei 'unhandled|assertion failed|SIGABRT' "$work/run.log"; then exit 1; fi
}

run_probe -app-arg=--legacy
for version in 100 110 120 200; do
    grep -q "metal API $version, .* color targets: PASS" "$work/run.log"
done
grep -q 'Compute readback and same-frame draw passed' "$work/run.log"
grep -q 'Metal driver options isolated: PASS' "$work/run.log"
run_probe -app-arg=--metal-commands=classic
grep -q 'Metal command queue classic, MSL ' "$work/run.log"
run_probe
grep -q 'PASS metal GPU skinning' "$work/run.log"
