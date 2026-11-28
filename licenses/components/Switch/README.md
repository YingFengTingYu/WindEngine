# Switch SDK 许可来源

本目录随 Switch 应用分发，保留使用到的公开 SDK 许可和源码中的版权声明。

- libnx 4.12.0：官方 [LICENSE.md](https://github.com/switchbrew/libnx/blob/v4.12.0/LICENSE.md)，原文复制，SHA-256 `5b6675f85016009624d29c9222201d3c0fc6a2d5c59253367f27d3e15011cdb2`。
- deko3d 0.5.0：官方 [LICENSE](https://github.com/devkitPro/deko3d/blob/v0.5.0/LICENSE)，zlib 许可，原文保存在 `LICENSE.deko3d.txt`。发布链接固定镜像中的 deko3d 0.5.0-1；UAM 1.1.0-1 仅在构建时运行。
- Mesa 20.1.0-rc3：devkitPro [switch-20.1.0-rc3](https://github.com/devkitPro/mesa/tree/05fc4b1d449b8fe12cf1a47b46c4a1c1f4e4e3a6) 的 `docs/license.html`，以及 Nouveau、GLSL 和 state tracker 源码中带许可条款的版权注释。相同注释合并来源路径，条款正文保持原文。
- libdrm_nouveau 1.0.1：devkitPro [源码](https://github.com/devkitPro/libdrm_nouveau/tree/137265185c95cf58ce94c7afecba14f895dac2a7) 各源文件和头文件中的许可注释；来源路径列在原文之前。

本次构建使用固定 devkitPro 镜像中的 libnx 4.12.0-1、switch-mesa 20.1.0-5、switch-libdrm_nouveau 1.0.1-2。上面的源码链接用于说明许可原文来源，不替代发行包的构建元数据。

- Mbed TLS 2.28.10：devkitPro `switch-mbedtls` 的 `libmbedx509.a`、`libmbedcrypto.a`，采用 Apache-2.0 许可分支。随附原始双许可文本 `MbedTLS-LICENSE.txt`。
- Mozilla CA 根证书包：来自 curl 的 [CA Extract](https://curl.se/docs/caextract.html)，MPL-2.0，版本及 SHA-256 记录于 Switch 宿主的 `Native/ca-bundle.lock.json`。随附许可 `Mozilla-CA-MPL-2.0.txt`。
