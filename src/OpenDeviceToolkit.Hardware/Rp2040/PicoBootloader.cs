using System.Security.Cryptography;

namespace OpenDeviceToolkit.Hardware.Rp2040;

/// <summary>A mounted RP2040/RP2350 BOOTSEL volume (mass storage).</summary>
public sealed record PicoVolume(string RootPath, string Label, string BoardInfo);

public sealed record Uf2Info(bool IsValid, int Blocks, uint FamilyId, string Reason, long Bytes);

public sealed record FlashResult(bool Ok, string Message, string? Volume = null);

/// <summary>
/// One thing a Pico can be turned into. Availability is stated honestly: only
/// roles the shipped firmware actually implements are marked implemented.
/// </summary>
public sealed record PicoRole(
    string Id,
    string Name,
    string Purpose,
    bool Implemented,
    string Notes);

/// <summary>
/// Detects a Pico in BOOTSEL mode and flashes a UF2 image. This is the
/// "make the Pico become the tool I need" step: the operator supplies (or
/// downloads) a UF2, ODT verifies it is a real UF2 and copies it to the
/// bootloader volume, which is how the RP2040 boot ROM flashes itself.
/// </summary>
public static class PicoBootloader
{
    private const uint MagicStart0 = 0x0A324655; // "UF2\n"
    private const uint MagicStart1 = 0x9E5D5157;
    private const uint MagicEnd = 0x0F216658;
    private const int BlockSize = 512;

    /// <summary>Roles the firmware in this repository can actually take.</summary>
    public static IReadOnlyList<PicoRole> Roles { get; } = new[]
    {
        new PicoRole("bridge", "RP2040 bridge", "Serial bridge exposing SAFE/VOLTAGE/SNIFF/CAPTURE over USB CDC", true,
            "Shipped in firmware/rp2040-bridge. This is what 'odt probe --port' talks to."),
        new PicoRole("logic-analyzer", "Single-channel logic analyzer", "PIO capture of one digital line at up to the samplerate in HELLO", true,
            "Same firmware; CAPTURE returns up to 1024 words. Multi-channel and protocol decode are not implemented."),
        new PicoRole("uart-sniffer", "UART sniffer", "Decode an async serial stream", false,
            "Not implemented in the current firmware. Today it can capture edges; decoding is done afterwards."),
        new PicoRole("swd-probe", "SWD/JTAG programmer", "CMSIS-DAP style debug access", false,
            "Not implemented. Requires a new firmware role; ODT reports it as unavailable rather than pretending."),
        new PicoRole("isp-programmer", "SPI/I2C flash programmer", "Read/write external flash chips", false,
            "Not implemented. Needs per-chipset voltage and timing control before it can be called safe.")
    };

    /// <summary>
    /// Finds mounted BOOTSEL volumes. Linux: common mount roots; Windows:
    /// drives labelled RPI-RP2.
    /// </summary>
    public static IReadOnlyList<PicoVolume> FindBootloaderVolumes()
    {
        var volumes = new List<PicoVolume>();

        if (OperatingSystem.IsWindows())
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady) continue;
                    if (!drive.VolumeLabel.Equals("RPI-RP2", StringComparison.OrdinalIgnoreCase)) continue;
                    volumes.Add(new PicoVolume(drive.RootDirectory.FullName, drive.VolumeLabel, ReadBoardInfo(drive.RootDirectory.FullName)));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A drive that disappears mid-scan is not an error worth failing on.
                }
            }
            return volumes;
        }

        var roots = new List<string>
        {
            "/media", "/run/media", "/mnt", "/Volumes", "/media/" + Environment.UserName, "/run/media/" + Environment.UserName
        };

        foreach (var root in roots.Where(Directory.Exists).Distinct(StringComparer.Ordinal))
        {
            IEnumerable<string> candidates;
            try
            {
                candidates = Directory.EnumerateDirectories(root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var candidate in candidates)
            {
                try
                {
                    var name = Path.GetFileName(candidate);
                    var isBootsel = name.Equals("RPI-RP2", StringComparison.OrdinalIgnoreCase)
                                    || File.Exists(Path.Combine(candidate, "INFO_UF2.TXT"));
                    if (!isBootsel) continue;
                    if (volumes.Any(v => v.RootPath == candidate)) continue;
                    volumes.Add(new PicoVolume(candidate, name, ReadBoardInfo(candidate)));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        return volumes;
    }

    private static string ReadBoardInfo(string root)
    {
        try
        {
            var info = Path.Combine(root, "INFO_UF2.TXT");
            if (!File.Exists(info)) return string.Empty;
            return string.Join(" | ", File.ReadAllLines(info).Take(4).Select(l => l.Trim()).Where(l => l.Length > 0));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// Validates a UF2 file by checking the first block's magic numbers. This
    /// catches the common mistake of copying a .bin, a zip or a truncated
    /// download into a bootloader volume.
    /// </summary>
    public static Uf2Info Inspect(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return new Uf2Info(false, 0, 0, $"File not found: {path}", 0);
            if (info.Length < BlockSize) return new Uf2Info(false, 0, 0, "File is smaller than one UF2 block (512 bytes).", info.Length);
            if (info.Length % BlockSize != 0) return new Uf2Info(false, 0, 0, "File size is not a multiple of 512 bytes; it is not a complete UF2.", info.Length);

            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            var magic0 = reader.ReadUInt32();
            var magic1 = reader.ReadUInt32();
            reader.ReadUInt32(); // flags
            reader.ReadUInt32(); // target address
            reader.ReadUInt32(); // payload size
            reader.ReadUInt32(); // block number
            reader.ReadUInt32(); // number of blocks
            var familyId = reader.ReadUInt32();

            stream.Position = BlockSize - 4;
            var magicEnd = reader.ReadUInt32();

            var blocks = (int)(info.Length / BlockSize);
            if (magic0 != MagicStart0 || magic1 != MagicStart1 || magicEnd != MagicEnd)
                return new Uf2Info(false, blocks, familyId, "Not a UF2 file (magic numbers do not match).", info.Length);

            return new Uf2Info(true, blocks, familyId, "Valid UF2 image.", info.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Uf2Info(false, 0, 0, ex.Message, 0);
        }
    }

    /// <summary>
    /// Copies a verified UF2 onto a BOOTSEL volume. The RP2040 boot ROM does
    /// the flashing and reboots itself, so success is confirmed by watching
    /// the volume disappear.
    /// </summary>
    public static async Task<FlashResult> FlashAsync(
        string uf2Path,
        IReadOnlyList<PicoVolume> volumes,
        Func<IReadOnlyList<PicoVolume>, bool>? waitForRemoval = null,
        CancellationToken ct = default)
    {
        var uf2 = Inspect(uf2Path);
        if (!uf2.IsValid) return new FlashResult(false, uf2.Reason);

        if (volumes.Count == 0)
            return new FlashResult(false,
                "No Pico in BOOTSEL mode found. Hold BOOTSEL while plugging the Pico in, then retry.");

        if (volumes.Count > 1)
            return new FlashResult(false,
                $"{volumes.Count} bootloader volumes found; refusing to guess. Re-plug only the target Pico.");

        var volume = volumes[0];
        var destination = Path.Combine(volume.RootPath, "firmware.uf2");

        try
        {
            var bytes = await File.ReadAllBytesAsync(uf2Path, ct).ConfigureAwait(false);
            await File.WriteAllBytesAsync(destination, bytes, ct).ConfigureAwait(false);

            var recheck = Inspect(destination);
            if (!recheck.IsValid)
                return new FlashResult(false, "The copy on the Pico did not verify; flash may be incomplete.", volume.RootPath);

            // The boot ROM unmounts the volume once it accepts the image.
            var removed = false;
            var waited = 0;
            while (waited < 30000 && !removed)
            {
                if (waitForRemoval is not null) removed = waitForRemoval(volumes);
                else removed = !Directory.Exists(volume.RootPath) || !File.Exists(destination);
                if (removed) break;
                await Task.Delay(500, ct).ConfigureAwait(false);
                waited += 500;
            }

            var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()[..16];
            return new FlashResult(true,
                removed
                    ? $"Flashed {uf2.Blocks} blocks ({bytes.Length} bytes, sha256 {hash}...). The Pico rebooted into the new firmware."
                    : $"Wrote {uf2.Blocks} blocks ({bytes.Length} bytes, sha256 {hash}...) but the volume did not disappear within 30 s. Check the board.",
                volume.RootPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new FlashResult(false, "Copy failed: " + ex.Message, volume.RootPath);
        }
    }
}
