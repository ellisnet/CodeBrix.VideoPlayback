using System;
using System.IO;
using System.Linq;
using CodeBrix.Imaging.ViewTransforms.Luts;
using CodeBrix.VideoPlayback.Authoring.Effects;
using CodeBrix.VideoPlayback.Color;
using CodeBrix.VideoPlayback.Effects;
using SilverAssertions;
using Xunit;
using PlaybackInterpolation = CodeBrix.VideoPlayback.Color.Luts.LutInterpolation;
using PlaybackTable = CodeBrix.VideoPlayback.Color.Luts.Lut3D;

namespace CodeBrix.VideoPlayback.Authoring.Tests.Luts;

/// <summary>
/// Checks the colour-grading provider this library registers for playback: a chain previewed through it holds
/// exactly the numbers the same chain is baked with.
/// </summary>
public class ColorGradingProviderTests
{
    public ColorGradingProviderTests()
    {
        CodeBrixVideoPlaybackAuthoring.RegisterColorGrading();
    }

    [Theory]
    [InlineData(PlaybackInterpolation.Tetrahedral, LutInterpolation.Tetrahedral)]
    [InlineData(PlaybackInterpolation.Trilinear, LutInterpolation.Trilinear)]
    public void A_previewed_chain_holds_exactly_the_numbers_it_is_baked_with(
        PlaybackInterpolation playback,
        LutInterpolation baking)
    {
        //Arrange - a table, curves only, a shaper feeding a table, and a table over a wider domain
        (string Path, double Percent)[] chain =
        {
            (LutTestAssets.Path("generated/teal_orange_strong_33.cube"), 100d),
            (LutTestAssets.Path("generated/gamma_2_2_1d_1024.cube"), 35d),
            (LutTestAssets.Path("found/smol-cube/shaper_3d.cube"), 60d),
            (LutTestAssets.Path("generated/domain_test_33.cube"), 45d),
        };
        EffectComposer composer = new EffectComposer(33) { Interpolation = playback };

        //Act
        foreach ((string path, double percent) in chain) LutEffect.FromCubeFile(path, percent).Compose(composer);

        Lut3D baked = LutComposer.Compose(
            chain.Select(step => LutLayer.FromCubeFile(step.Path, step.Percent)).ToArray(),
            new LutComposerOptions { OutputSize = 33, Interpolation = baking });

        //Assert
        composer.ToLut3D().Values.ToArray().Should().Equal(baked.Values.ToArray());
    }

    [Fact]
    public void A_finished_table_is_mixed_in_exactly_as_the_baking_composer_mixes_it()
    {
        //Arrange
        Lut3D twist = TestTables.Twist(17);
        Lut3D curve = TestTables.Curve(17, 2.4f);
        EffectComposer composer = new EffectComposer(33);

        //Act
        composer.ApplyLut(AuthoringColorGrading.ToPlaybackTable(twist), 70d);
        composer.ApplyLut(AuthoringColorGrading.ToPlaybackTable(curve), 35d);

        Lut3D baked = LutComposer.Compose(
            new[] { new LutLayer(twist, 70d), new LutLayer(curve, 35d) },
            new LutComposerOptions { OutputSize = 33 });

        //Assert
        composer.ToLut3D().Values.ToArray().Should().Equal(baked.Values.ToArray());
    }

    [Fact]
    public void A_file_is_named_after_its_title_or_itself_and_applied_at_the_percentage_asked_for()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("provider-names");
        string titled = work.File("titled.cube");
        string plain = work.File("cool-grade.cube");
        CubeLutFile.Write(TestTables.Twist(9), titled, "My look");
        CubeLutFile.Write(TestTables.Twist(9), plain);

        //Act
        LutEffect whole = LutEffect.FromCubeFile(titled);
        LutEffect quarter = LutEffect.FromCubeFile(plain, 25d);

        //Assert
        whole.Name.Should().Be("My look");
        whole.ApplyAtPercent.Should().Be(100d);
        whole.Grade.Should().NotBeNull();
        whole.Lut3D.Should().BeNull();
        quarter.Name.Should().Be("cool-grade");
        quarter.ApplyAtPercent.Should().Be(25d);
    }

    [Fact]
    public void A_stream_is_read_like_a_file()
    {
        //Arrange
        using MemoryStream stream = new MemoryStream();
        CubeLutFile.Write(TestTables.Twist(9), stream);
        stream.Position = 0;

        //Act
        IColorGrade grade = ColorGrading.Provider.ReadCube(stream, "from memory");

        //Assert
        grade.Name.Should().Be("from memory");
        stream.CanRead.Should().BeTrue();
    }

    [Fact]
    public void A_missing_and_a_broken_file_are_reported_as_file_problems()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("provider-errors");
        string broken = work.File("broken.cube");
        File.WriteAllText(broken, "LUT_3D_SIZE 2\n0 0 0\n");
        Action missing = () => LutEffect.FromCubeFile(work.File("nowhere.cube"));
        Action unreadable = () => LutEffect.FromCubeFile(broken);

        //Act
        //Assert
        missing.Should().Throw<FileNotFoundException>();
        unreadable.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void A_layer_made_in_code_becomes_an_effect_with_its_own_percentage()
    {
        //Arrange
        LutLayer curves = new LutLayer(TestTables.Gamma(256, 2.2f), 40d, "gamma");
        EffectComposer composer = new EffectComposer(33);

        //Act
        LutEffect effect = AuthoringColorGrading.CreateEffect(curves);
        effect.Compose(composer);

        //Assert
        effect.Name.Should().Be("gamma");
        effect.ApplyAtPercent.Should().Be(40d);
        composer.ToLut3D().Values.ToArray().Should().Equal(
            LutComposer.Compose(new[] { curves }, new LutComposerOptions { OutputSize = 33 }).Values.ToArray());
    }

    [Fact]
    public void A_table_carried_to_playback_keeps_its_numbers_and_its_domain()
    {
        //Arrange
        Lut3D table = new Lut3D(
            2,
            Lut3D.CreateIdentity(2).Values.ToArray(),
            new[] { -0.5f, 0f, 0f },
            new[] { 1.5f, 1f, 4f });

        //Act
        PlaybackTable carried = AuthoringColorGrading.ToPlaybackTable(table);

        //Assert
        carried.Size.Should().Be(2);
        carried.Values.ToArray().Should().Equal(table.Values.ToArray());
        carried.DomainMinimum.ToArray().Should().Equal(table.DomainMinimum.ToArray());
        carried.DomainMaximum.ToArray().Should().Equal(table.DomainMaximum.ToArray());
    }
}
