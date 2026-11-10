using System;
using System.IO;
using CodeBrix.VideoPlayback.Authoring.Internal;
using Microsoft.Win32.SafeHandles;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoPlayback.Authoring.Tests.Live;

/// <summary>
/// The live writer's packet journal reads back every WHOLE packet - and stops at a partly written or damaged one,
/// as a crash leaves it.
/// </summary>
public class LivePacketJournalTests
{
    [Fact]
    public void TryRead_returns_the_header_and_every_packet_as_written()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("journal-read");
        string path = Write(work, 3);

        //Act
        bool read = LivePacketJournal.TryRead(path, out LivePacketJournal.Contents contents);

        //Assert
        read.Should().BeTrue();
        contents.CodecId.Should().Be("opus");
        contents.SampleRate.Should().Be(48000);
        contents.Channels.Should().Be(2);
        contents.CodecPrivate.Should().Equal(new byte[] { 9, 8, 7 });
        contents.Packets.Count.Should().Be(3);
        contents.Packets[2].Data.Should().Equal(new byte[] { 2, 3, 4, 5, 6 });
        contents.Packets[2].Timestamp.Should().Be(TimeSpan.FromMilliseconds(40));
        contents.Packets[2].Duration.Should().Be(TimeSpan.FromMilliseconds(20));
        contents.Packets[2].SampleCount.Should().Be(960);
        contents.TotalSamples.Should().Be(3 * 960);
        contents.DroppedBytes.Should().Be(0);
    }

    [Fact]
    public void ReadData_reads_each_packet_back_through_one_open_handle()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("journal-handle");
        string path = Write(work, 3);
        LivePacketJournal.TryRead(path, out LivePacketJournal.Contents contents);

        //Act
        using SafeFileHandle handle = LivePacketJournal.OpenForReading(path);
        byte[] second = contents.Packets[1].ReadData(handle);
        byte[] third = contents.Packets[2].ReadData(handle);

        //Assert
        second.Should().Equal(contents.Packets[1].Data);
        third.Should().Equal(new byte[] { 2, 3, 4, 5, 6 });
        contents.Packets[2].Length.Should().Be(5);
    }

    [Fact]
    public void TryRead_stops_at_a_partly_written_last_packet()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("journal-cut");
        string path = Write(work, 4);
        LiveTestMedia.CutTail(path, 2);

        //Act
        LivePacketJournal.TryRead(path, out LivePacketJournal.Contents contents);

        //Assert
        contents.Packets.Count.Should().Be(3);
        contents.DroppedBytes.Should().Be(28 + 5 - 2);
    }

    [Fact]
    public void TryRead_stops_at_a_packet_whose_checksum_does_not_match()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("journal-damaged");
        string path = Write(work, 3);
        byte[] bytes = File.ReadAllBytes(path);
        bytes[^1] ^= 0xFF;
        File.WriteAllBytes(path, bytes);

        //Act
        LivePacketJournal.TryRead(path, out LivePacketJournal.Contents contents);

        //Assert
        contents.Packets.Count.Should().Be(2);
    }

    [Fact]
    public void TryRead_refuses_a_damaged_header_or_a_missing_file()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("journal-header");
        string path = Write(work, 1);
        byte[] bytes = File.ReadAllBytes(path);
        bytes[10] ^= 0xFF;
        File.WriteAllBytes(path, bytes);

        //Act
        bool damaged = LivePacketJournal.TryRead(path, out LivePacketJournal.Contents contents);
        bool missing = LivePacketJournal.TryRead(work.File("nothing.packets"), out _);

        //Assert
        damaged.Should().BeFalse();
        contents.Should().BeNull();
        missing.Should().BeFalse();
    }

    private static string Write(WorkFolder work, int packets)
    {
        string path = work.File("audio.packets");
        using LivePacketJournal journal = LivePacketJournal.Create(path, "opus", 48000, 2, new byte[] { 9, 8, 7 });
        for (int i = 0; i < packets; i++)
        {
            journal.Append(
                new byte[] { (byte)i, (byte)(i + 1), (byte)(i + 2), (byte)(i + 3), (byte)(i + 4) },
                TimeSpan.FromMilliseconds(20 * i),
                TimeSpan.FromMilliseconds(20),
                960);
        }

        journal.Packets.Should().Be(packets);
        return path;
    }
}
