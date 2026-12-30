namespace BetterClipboard.Core.Tests;

/// <summary>
/// The tests' own PNG reader (<see cref="PngPixels"/>) against files another program wrote (Pillow, as the picture tool uses it): a reader
/// that reads wrong would let a picture through whose drawn pointer clicks beside the button.
/// </summary>
public sealed class PngPixelsTests
{
    /// <summary>
    /// One picture of three by two pixels in the three forms the tools write: a transparent pixel, red, white; dark gray, half-transparent
    /// blue, white. RGB has no transparency, so there the first pixel is black and the blue one opaque.
    /// </summary>
    public static TheoryData<string, string, bool> Forms => new()
    {
        { "RGBA", "iVBORw0KGgoAAAANSUhEUgAAAAMAAAACCAYAAACddGYaAAAADHRFWHRPdmVyAEJDLVRFU1Rh051RAAAAHklEQVR42gXBAQEAIAzAoPW5djTeWyFUtQWac5UHH4FDDMLZfD/8AAAAAElFTkSuQmCC", true },
        { "a table of colors", "iVBORw0KGgoAAAANSUhEUgAAAAMAAAACCAMAAACqqpYoAAAADHRFWHRPdmVyAEJDLVRFU1Rh051RAAAAM1BMVEUAAAAAAP8rLC3IAAD///8AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQf3GHAAAAEXRSTlMAgP///wAAAAAAAAAAAAAAAIHVrWcAAAAQSURBVHjaY2BgZmFgYmQBAAA6AA+SR6DcAAAAAElFTkSuQmCC", true },
        { "RGB", "iVBORw0KGgoAAAANSUhEUgAAAAMAAAACCAIAAAASFvFNAAAADHRFWHRPdmVyAEJDLVRFU1Rh051RAAAAHElEQVR42gXBAQEAMAjAIPp4+1ew1Q5wVOYtVR8+hAhG3q2VNgAAAABJRU5ErkJggg==", false },
    };

    /// <summary>Every form gives the same colors, and a table's color its own opacity.</summary>
    /// <param name="form">The form, for the test's name.</param>
    /// <param name="file">The file, in Base64.</param>
    /// <param name="transparent">Whether the form has transparency.</param>
    [Theory]
    [MemberData(nameof(Forms))]
    public void Pixels_AreReadInEveryForm(string form, string file, bool transparent)
    {
        string path = Path.Combine(Path.GetTempPath(), $"BC-TEST-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(path, Convert.FromBase64String(file));
        try
        {
            var picture = new PngPixels(path);
            Assert.Equal((3, 2), (picture.Width, picture.Height));
            Assert.True(picture[0, 0] == (0, 0, 0, transparent ? (byte)0 : byte.MaxValue), form);
            Assert.Equal((200, 0, 0, byte.MaxValue), picture[1, 0]);
            Assert.Equal((255, 255, 255, byte.MaxValue), picture[2, 0]);
            Assert.Equal((43, 44, 45, byte.MaxValue), picture[0, 1]);
            Assert.Equal((0, 0, 255, transparent ? (byte)128 : byte.MaxValue), picture[1, 1]);
            Assert.Equal(picture[2, 0], picture[2, 1]);
            Assert.Equal("BC-TEST", picture.Text("Over"));
            Assert.Throws<ArgumentOutOfRangeException>(() => picture[3, 0]);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
