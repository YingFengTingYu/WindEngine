# Basis Universal notice

Basis Universal™ Supercompressed GPU Texture Compression Library

Copyright © 2016–2026 Binomial LLC. All rights reserved except as granted
under the Apache License 2.0. “Basis Universal” is a trademark of Binomial LLC.
The library, examples, tools, specifications and wiki are covered by that
license unless otherwise indicated.

WindEngine includes modified C# ports and adaptations of the Basis Universal
UASTC and ETC1S transcoders. The original UASTC port is based on revision `9bebe16726b3a61c8c213eeee3b7cffb462ef34e`:
https://github.com/BinomialLLC/basis_universal/tree/9bebe16726b3a61c8c213eeee3b7cffb462ef34e/transcoder

WindEngine changed the entry points and integrated the block transcoders with
its KTX2 loader, and uses dedicated palette/block operations for additional
outputs. The pixel decoder also includes MIT-licensed code from
TextureCompressor.

This software, documentation and specifications are provided “as is” without
warranty of any kind. See sections 7 and 8 of the Apache License 2.0.
