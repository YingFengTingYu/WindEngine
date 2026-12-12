namespace WindEngine.Graphics.Imaging;

[Flags]
public enum ImageDataLocation
{
    None = 0,
    Cpu = 1,
    Gpu = 2,
    CpuAndGpu = Cpu | Gpu
}
