using WindEngine.Graphics.Imaging;
using System.IO;

namespace WindEngine.Animation.Spine
{
    internal interface ISpineResourceProvider
    {
        Stream Open(string resourceId);
        Image GetImage(string resourceId);
    }
}
