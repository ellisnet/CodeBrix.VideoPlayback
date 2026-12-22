using System.Globalization;
using System.IO;
using System.Text;
using CodeBrix.VideoPlayback.Color.Luts;

namespace CodeBrix.VideoPlayback.Tests;

/// <summary>
/// Writes and reads plain 0-to-1 three-dimensional ".cube" files, for the tests that hand FFmpeg the table they
/// apply themselves. The playback library reads no such file on its own; a provider does that.
/// </summary>
internal static class TestCubeFile
{
    /// <summary>Writes a table.</summary>
    /// <param name="lut">The table.</param>
    /// <param name="path">Where.</param>
    internal static void Write(Lut3D lut, string path)
    {
        StringBuilder text = new StringBuilder("LUT_3D_SIZE " + lut.Size + "\n");
        for (int i = 0; i < lut.Values.Length; i += 3)
        {
            text.Append(CultureInfo.InvariantCulture, $"{lut.Values[i]:F9} {lut.Values[i + 1]:F9} {lut.Values[i + 2]:F9}\n");
        }

        File.WriteAllText(path, text.ToString());
    }

    /// <summary>Reads a table.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The table.</returns>
    internal static Lut3D Read(string path)
    {
        int size = 0;
        int count = 0;
        float[] values = null;
        foreach (string line in File.ReadLines(path))
        {
            string[] words = line.Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 2 && words[0] == "LUT_3D_SIZE")
            {
                size = int.Parse(words[1], CultureInfo.InvariantCulture);
                values = new float[size * size * size * 3];
            }
            else if (words.Length == 3 && values != null && float.TryParse(words[0], CultureInfo.InvariantCulture, out _))
            {
                foreach (string word in words) values[count++] = float.Parse(word, CultureInfo.InvariantCulture);
            }
        }

        return new Lut3D(size, values);
    }
}
