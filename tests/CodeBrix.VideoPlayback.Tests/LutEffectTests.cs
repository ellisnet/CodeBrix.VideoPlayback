using System;
using System.IO;
using CodeBrix.VideoPlayback.Color;
using CodeBrix.VideoPlayback.Color.Luts;
using CodeBrix.VideoPlayback.Effects;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoPlayback.Tests;

/// <summary>
/// Checks the lookup effect: the strength it is applied at, where it can be read from, and that composing it
/// folds it into the grid.
/// </summary>
public class LutEffectTests
{
    [Fact]
    public void An_effect_applies_its_whole_table_unless_it_is_told_otherwise()
    {
        //Arrange & Act
        LutEffect whole = new LutEffect(TestLuts.Invert(9));
        LutEffect half = new LutEffect(TestLuts.Invert(9), "half an inversion", 50d);

        //Assert
        whole.ApplyAtPercent.Should().Be(100d);
        half.ApplyAtPercent.Should().Be(50d);
        half.Name.Should().Be("half an inversion");
    }

    [Fact]
    public void An_inversion_at_half_strength_puts_every_colour_on_mid_grey()
    {
        //Arrange - lerp(c, 1 - c, 0.5) = 0.5 for every c
        EffectComposer composer = new EffectComposer(9);
        LutEffect half = new LutEffect(TestLuts.Invert(9), "half", 50d);

        //Act
        half.Compose(composer);

        //Assert
        composer.GetNode(0, 8, 4, out float red, out float green, out float blue);
        red.Should().BeApproximately(0.5f, 1e-6f);
        green.Should().BeApproximately(0.5f, 1e-6f);
        blue.Should().BeApproximately(0.5f, 1e-6f);
    }

    [Fact]
    public void An_effect_at_nothing_leaves_the_grid_exactly_as_it_found_it()
    {
        //Arrange
        EffectComposer composer = new EffectComposer(5);
        LutEffect nothing = new LutEffect(TestLuts.Invert(5), "nothing", 0d);

        //Act
        nothing.Compose(composer);

        //Assert
        composer.GetNode(4, 4, 4, out float red, out float green, out float blue);
        red.Should().Be(1f);
        green.Should().Be(1f);
        blue.Should().Be(1f);
    }

    [Fact]
    public void A_finished_table_needs_no_provider()
    {
        //Arrange
        IColorGradingProvider before = ColorGrading.Provider;
        ColorGrading.Clear();

        try
        {
            //Act
            Lut3D composed = EffectComposer.Compose([new LutEffect(TestLuts.Invert(9), "invert", 100d)], 9);

            //Assert
            composed.Values.ToArray().Should().Equal(TestLuts.Invert(9).Values.ToArray());
        }
        finally
        {
            if (before != null) ColorGrading.Register(before);
        }
    }

    [Fact]
    public void A_cube_file_without_a_provider_is_refused_with_what_to_do_about_it()
    {
        //Arrange
        IColorGradingProvider before = ColorGrading.Provider;
        ColorGrading.Clear();
        Action reading = () => LutEffect.FromCubeFile("teal.cube", 60d);

        try
        {
            //Act
            //Assert
            reading.Should().Throw<InvalidOperationException>()
                .WithMessage("*'teal.cube' cannot be read*CodeBrixVideoPlaybackAuthoring.RegisterColorGrading()*finished Lut3D table*");
        }
        finally
        {
            if (before != null) ColorGrading.Register(before);
        }
    }

    [Fact]
    public void A_cube_file_is_read_by_the_provider_registered_last()
    {
        //Arrange
        IColorGradingProvider before = ColorGrading.Provider;

        try
        {
            ColorGrading.Register(new HalvingProvider("first"));
            ColorGrading.Register(new HalvingProvider("second"));
            EffectComposer composer = new EffectComposer(5);

            //Act
            LutEffect effect = LutEffect.FromCubeFile("teal.cube", 50d);
            effect.Compose(composer);

            //Assert - white at half strength of a halving: 1 + (0.5 - 1) * 0.5
            effect.Name.Should().Be("second: teal.cube");
            effect.Lut3D.Should().BeNull();
            effect.Grade.Should().NotBeNull();
            composer.GetNode(4, 4, 4, out float red, out _, out _);
            red.Should().Be(0.75f);
        }
        finally
        {
            ColorGrading.Clear();
            if (before != null) ColorGrading.Register(before);
        }
    }

    [Theory]
    [InlineData(-5d, 0d)]
    [InlineData(250d, 100d)]
    public void A_percentage_outside_zero_to_a_hundred_is_clamped(double asked, double expected)
    {
        //Act
        LutEffect table = new LutEffect(TestLuts.Invert(5), "table", asked);
        LutEffect grade = new LutEffect(new HalvingGrade("grade"), asked);

        //Assert
        table.ApplyAtPercent.Should().Be(expected);
        grade.ApplyAtPercent.Should().Be(expected);
    }

    [Fact]
    public void A_percentage_that_is_not_a_number_is_refused()
    {
        //Arrange
        Action creating = () => _ = new LutEffect(TestLuts.Invert(5), "table", double.NaN);

        //Act
        //Assert
        creating.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void The_composer_folds_by_the_method_it_is_told_to_use()
    {
        //Arrange
        Lut3D curved = Curve(17, 2.4f);
        EffectComposer tetrahedral = new EffectComposer(33);
        EffectComposer trilinear = new EffectComposer(33) { Interpolation = LutInterpolation.Trilinear };

        //Act
        tetrahedral.ApplyLut(curved);
        trilinear.ApplyLut(curved);

        //Assert
        tetrahedral.Interpolation.Should().Be(LutInterpolation.Tetrahedral);

        tetrahedral.GetNode(5, 12, 20, out float tetraRed, out _, out _);
        trilinear.GetNode(5, 12, 20, out float triRed, out _, out _);
        Math.Abs(tetraRed - triRed).Should().BeLessThan(0.05f);
    }

    private static Lut3D Curve(int size, float exponent)
    {
        float[] values = new float[size * size * size * 3];
        float last = size - 1;
        int index = 0;

        for (int blue = 0; blue < size; blue++)
        {
            for (int green = 0; green < size; green++)
            {
                for (int red = 0; red < size; red++)
                {
                    values[index++] = MathF.Pow(red / last, exponent);
                    values[index++] = MathF.Pow(green / last, exponent);
                    values[index++] = MathF.Pow(blue / last, exponent);
                }
            }
        }

        return new Lut3D(size, values);
    }

    private sealed class HalvingProvider : IColorGradingProvider
    {
        internal HalvingProvider(string name)
        {
            Name = name;
        }

        public string Name { get; }

        public IColorGrade ReadCubeFile(string path) => new HalvingGrade(Name + ": " + path);

        public IColorGrade ReadCube(Stream stream, string fallbackName) => new HalvingGrade(fallbackName);
    }

    private sealed class HalvingGrade : IColorGrade
    {
        internal HalvingGrade(string name)
        {
            Name = name;
        }

        public string Name { get; }

        public void Apply(Span<float> colors, double applyAtPercent, LutInterpolation interpolation)
        {
            foreach (ref float value in colors) value += ((value * 0.5f) - value) * (float)(applyAtPercent / 100d);
        }
    }
}
