namespace WindEngine.Platforms.Windows.Input.Sdl
{
    using System;

    // SDL 3.4.16 SDL_hidapi_ps4.c / SDL_hidapi_ps5.c 的输入相关识别和接收器例外。
    // 输出能力由具体驱动单独限定；许可见 licenses/components/SDL-Input/SDL-License.txt。
    internal sealed record SdlSonyDeviceProfile(bool DualSense, bool OriginalSony, bool AlternateReport, bool Receiver, bool NaconTimestamp)
    {
        internal bool IsDualSenseEdge { get; init; }
        internal bool VibrationSupported { get; init; } = OriginalSony;
        internal bool LightbarSupported { get; init; } = OriginalSony;

        internal static readonly SdlSonyDeviceProfile SonyPs5 = new(true, true, false, false, false);
        internal static readonly SdlSonyDeviceProfile SonyPs4 = new(false, true, false, false, false);
        internal static SdlSonyDeviceProfile Detect(ushort vendor, ushort product, SdlControllerType family, IWindowsHidFeatureTransport transport)
        {
            if (!SdlControllerRules.IsSonyCandidate(vendor, product, family))
            {
                return null;
            }

            bool known = family is SdlControllerType.PS4Controller or SdlControllerType.PS5Controller;
            bool ps5 = family == SdlControllerType.PS5Controller;
            bool sony = vendor == 0x054C;
            bool razerAlternate = vendor == 0x1532 && product is 0x100B or 0x100C or 0x1012 or 0x1024 or 0x1026;
            bool alternate = razerAlternate;
            bool vibration = sony;
            bool lightbar = sony;
            bool hasCapabilities = false;
            if (!sony)
            {
                Span<byte> capabilities = stackalloc byte[64];
                capabilities.Clear();
                capabilities[0] = 3;
                int count = transport?.GetFeature(capabilities) ?? -1;
                if (count == 48 && capabilities[2] is 0x27 or 0x28)
                {
                    bool detectedPs5 = capabilities[2] == 0x28;
                    if (known && ps5 != detectedPs5)
                    {
                        return null;
                    }

                    ps5 = detectedPs5;
                    alternate = ps5;
                    hasCapabilities = true;
                    vibration = (capabilities[4] & 0x08) != 0;
                    lightbar = (capabilities[4] & 0x04) != 0;
                }
                else if (!known && !razerAlternate)
                {
                    return null;
                }
            }

            // SDL 的型号例外：Raiju PS4 无能力报告，Nacon PS5 漏报震动位。
            if (!ps5 && vendor == 0x1532 && !hasCapabilities)
            {
                vibration = true;
            }

            if (ps5 && hasCapabilities && vendor == 0x3285 && product is 0x0D18 or 0x0D19)
            {
                vibration = true;
            }

            // Victrix FS 的效果输出会导致设备重启时挂起，上游明确禁止发送。
            if (!ps5 && vendor == 0x0E6F && product is 0x0203 or 0x0207)
            {
                vibration = false;
            }

            bool naconPs4 = vendor == 0x3285 && product == 0x0D16;
            bool receiver = ps5 ? (vendor == 0x3285 && product == 0x0D18) || (vendor == 0x1532 && product is 0x100C or 0x1026) : naconPs4 || (sony && product == 0x0BA0);
            return new SdlSonyDeviceProfile(ps5, sony, alternate, receiver, naconPs4)
            {
                IsDualSenseEdge = sony && product == 0x0DF2,
                VibrationSupported = vibration,
                LightbarSupported = lightbar
            };
        }
    }
}
