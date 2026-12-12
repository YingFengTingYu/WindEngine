using WindEngine.Graphics.Imaging;
using System.IO;

namespace WindEngine
{
    internal interface ISpineResourceProvider
    {
        Stream Open(string resourceId);
        Image GetImage(string resourceId);
    }
}
