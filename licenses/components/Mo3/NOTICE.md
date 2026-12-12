# WindEngine.Audio.Tracker.Decoder third-party attribution

The managed MO3 reader, music-data LZ decompressor, delta/prediction sample
unpacker, and XM command conversion are adapted from OpenMPT's
`soundlib/Load_mo3.cpp`, tag `libopenmpt-0.8.7`.

- Source: https://github.com/OpenMPT/openmpt/tree/libopenmpt-0.8.7
- License: BSD-3-Clause; the unmodified upstream text is in
  `LICENSE.OpenMPT.txt` next to this notice.
- Original authors: Johannes Schultz / OpenMPT Developers. The upstream
  decompression routines were based on the open-source UNMO3 project by
  Laurent Clévy and relicensed to BSD with the author's permission, as
  recorded in the upstream source file.
- The C# adaptation adds explicit format limits and unsupported-feature
  diagnostics. It does not include a native decoder or claim full MO3 support.

Playback algorithms and lookup tables adapted from the same OpenMPT version
retain source attribution in their individual files and use the same BSD
license. The managed implementation is experimental and is not a claim of
PCM identity with libopenmpt.

Float-to-int16 conversion follows `src/openmpt/soundbase/SampleConvert.hpp`
from the same pinned version, including the non-MSVC rounding branch used
by the project's Clang/GCC builds. The managed vectorization is original
C# code using portable .NET APIs and retains a scalar fallback.

Managed sample decoders are used as pinned NuGet package dependencies:

- `NVorbis` 0.10.5, Andrew Ward, MIT license.
  Source: https://github.com/NVorbis/NVorbis
  The license supplied in the NuGet package is retained at
  `../NVorbis/LICENSE` in the source and distribution license trees.
  Package SHA-256:
  `d432921dc2be29c062a95cae247e12955c9b709fd347823d01dfd68a16c5387a`.
- `NLayer` 3.0.0, Mark Heath and Andrew Ward, MIT license.
  Source: https://github.com/naudio/NLayer/tree/046c7ce422970f8f0f0bc205d6c6341bcb7debf1
  Commit recorded by the package's `.nuspec` metadata.
  The unmodified upstream license is retained in `../NLayer/LICENSE.NLayer.txt`.
  Package SHA-256:
  `625b215f76453180d499c203f711aceedcce6e855c86a65716c0b1275afcb9c6`.

The Tracker package also uses the OpenMPT soundlib loader code as a format reference
for XM, IT, MOD, S3M, and MTM (Load_xm.cpp, Load_it.cpp, ITCompression.cpp,
ITTools.cpp, Load_mod.cpp, MODTools.cpp, Load_s3m.cpp, S3MTools.h, and Load_mtm.cpp).
The OpenMPT BSD 3-Clause license is in LICENSE.OpenMPT.txt.


All ported algorithms are attributed to the pinned upstream sources above.

The OPL register adapter follows `soundlib/OPL.cpp` under the OpenMPT BSD
license, including Schism Tracker contributions relicensed with permission.
The managed Opal synthesizer follows `soundlib/opal.h` from the same pinned
release. Opal was released into the public domain by Shayde / Reality; the
upstream attribution, including subsequent fixes, is retained in
`LICENSE.Opal.txt`. No native emulator is used at runtime.
