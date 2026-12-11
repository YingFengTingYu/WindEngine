using System.Runtime.Serialization;
using Spine;

internal static class SpineBinaryEndianTests
{
    public static void Run()
    {
        byte[] data = Convert.FromHexString(
            "0000000000000000" + // Hash.
            "06342E332E30" + // Version "4.3.0".
            "3FC00000C01000004206000041CE000042C80000" + // Bounds and reference scale.
            "00000105726F6F74" + // No optional data or strings; one bone named "root".
            "414800003F400000BF0000003F8000003FC000003E800000BE000000" + // Bone setup pose.
            "0040D0000000" + // Inherit mode, length, and skin requirement.
            "000000000000"); // No slots, constraints, skins, events, or animations.

        using var input = new ShortReadStream(data);
        var reader = new SkeletonBinary(new AtlasAttachmentLoader());
        var skeleton = reader.ReadSkeletonData(input);
        if (skeleton.Version != "4.3.0" || skeleton.X != 1.5f || skeleton.Y != -2.25f ||
            skeleton.Width != 33.5f || skeleton.Height != 25.75f || skeleton.ReferenceScale != 100f)
            throw new InvalidOperationException($"Incorrect Spine binary bounds: {skeleton.X}, {skeleton.Y}, {skeleton.Width}, {skeleton.Height}, {skeleton.ReferenceScale}.");

        var root = skeleton.Bones.Items[0];
        var pose = root.GetSetupPose();
        if (skeleton.Bones.Count != 1 || root.Name != "root" || root.Length != 6.5f ||
            pose.Rotation != 12.5f || pose.X != 0.75f || pose.Y != -0.5f ||
            pose.ScaleX != 1f || pose.ScaleY != 1.5f || pose.ShearX != 0.25f || pose.ShearY != -0.125f ||
            input.Position != data.Length)
            throw new InvalidOperationException("Incorrect Spine binary bone pose or input length.");

        using var truncated = new ShortReadStream(data[..17]); // Stops within the first float.
        try
        {
            reader.ReadSkeletonData(truncated);
        }
        catch (SerializationException error) when (error.InnerException is EndOfStreamException)
        {
            return;
        }

        throw new InvalidOperationException("A truncated Spine binary float was accepted.");
    }

    private sealed class ShortReadStream(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public override int Read(byte[] buffer, int offset, int count)
            => base.Read(buffer, offset, Math.Min(count, 1));
    }
}
