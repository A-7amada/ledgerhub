using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace LedgerHub.Infrastructure.Services;

public sealed record BackupResult(string FileName, int Tables, long Rows, long Bytes);

/// <summary>
/// LH-148: a logical backup of the whole database, written as one table per block.
/// The dump is taken with COPY ... TO STDOUT in CSV form, so it does not depend on a pg_dump binary whose
/// version has to match the server, and it can be restored by the same code path.
/// Layout per table: a header line "##TABLE &lt;schema.table&gt; &lt;bytes&gt;" followed by exactly that many
/// bytes of CSV. The byte length makes the framing safe even when a field holds a newline.
/// </summary>
public class LogicalBackupService
{
    private readonly string _cs;
    public LogicalBackupService(string connectionString) => _cs = connectionString;

    private static async Task<List<string>> TablesAsync(NpgsqlConnection c)
    {
        await using var cmd = c.CreateCommand();
        // Bare table names in the public schema: they match what pg_constraint reports, so the foreign-key
        // order lines up, and they quote correctly in COPY and TRUNCATE.
        cmd.CommandText = """
            select table_name
            from information_schema.tables
            where table_type = 'BASE TABLE' and table_schema = 'public'
            order by 1
            """;
        var list = new List<string>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add(r.GetString(0));
        return list;
    }

    /// <summary>Writes the whole database into <paramref name="output"/> and reports what it wrote.</summary>
    public async Task<BackupResult> DumpAsync(Stream output, string fileName, CancellationToken ct = default)
    {
        await using var c = new NpgsqlConnection(_cs);
        await c.OpenAsync(ct);
        var tables = await TablesAsync(c);
        long rows = 0;
        foreach (var table in tables)
        {
            using var buffer = new MemoryStream();
            using (var export = await c.BeginTextExportAsync($"COPY {Quote(table)} TO STDOUT (FORMAT csv)", ct))
            {
                var writer = new StreamWriter(buffer, new UTF8Encoding(false), 8192, leaveOpen: true);
                var chars = new char[8192];
                int n;
                while ((n = await export.ReadAsync(chars, 0, chars.Length)) > 0)
                    await writer.WriteAsync(chars.AsMemory(0, n));
                await writer.FlushAsync();
            }
            var bytes = buffer.ToArray();
            rows += CountRows(bytes);
            var header = Encoding.UTF8.GetBytes($"##TABLE {table} {bytes.Length}\n");
            await output.WriteAsync(header, ct);
            await output.WriteAsync(bytes, ct);
        }
        var trailer = Encoding.UTF8.GetBytes("##END\n");
        await output.WriteAsync(trailer, ct);
        await output.FlushAsync(ct);
        return new BackupResult(fileName, tables.Count, rows, output.Length);
    }

    private static long CountRows(byte[] csv)
    {
        if (csv.Length == 0) return 0;
        long n = 0;
        foreach (var b in csv) if (b == (byte)'\n') n++;
        // COPY csv ends every row with a newline, so the count of newlines is the row count.
        return n;
    }

    /// <summary>
    /// Replaces the contents of every table in the bundle. Destructive by design: it is a restore.
    /// The bundle is copied to a temporary file first so it can be read twice: once to find the blocks,
    /// once to load them in an order that respects foreign keys.
    /// </summary>
    public async Task<BackupResult> RestoreAsync(Stream input, CancellationToken ct = default)
    {
        var temp = Path.GetTempFileName();
        try
        {
            await using (var file = File.Create(temp)) await input.CopyToAsync(file, ct);
            var blocks = new List<(string Table, long Offset, int Length)>();
            await using (var read = File.OpenRead(temp))
            {
                while (true)
                {
                    var header = await ReadHeaderAsync(read, ct);
                    if (header == null) break;
                    if (header == "##END") break;
                    var parts = header.Split(' ');
                    if (parts.Length != 3 || parts[0] != "##TABLE") throw new InvalidDataException($"Unexpected header '{header}'.");
                    blocks.Add((parts[1], read.Position, int.Parse(parts[2])));
                    read.Seek(int.Parse(parts[2]), SeekOrigin.Current);
                }
            }

            await using var c = new NpgsqlConnection(_cs);
            await c.OpenAsync(ct);
            var order = await LoadOrderAsync(c);
            var wanted = blocks.Select(b => b.Table).ToHashSet();
            var sequenced = order.Where(wanted.Contains).ToList();
            sequenced.AddRange(blocks.Select(b => b.Table).Where(t => !sequenced.Contains(t)));

            await using (var truncate = c.CreateCommand())
            {
                truncate.CommandText = "TRUNCATE " + string.Join(", ", order.Select(Quote)) + " CASCADE";
                await truncate.ExecuteNonQueryAsync(ct);
            }

            long rows = 0;
            await using var source = File.OpenRead(temp);
            foreach (var table in sequenced)
            {
                foreach (var block in blocks.Where(b => b.Table == table))
                {
                    source.Seek(block.Offset, SeekOrigin.Begin);
                    var payload = new byte[block.Length];
                    var read = 0;
                    while (read < block.Length)
                    {
                        var n = await source.ReadAsync(payload.AsMemory(read, block.Length - read), ct);
                        if (n == 0) throw new InvalidDataException("The backup ends in the middle of a table.");
                        read += n;
                    }
                    rows += CountRows(payload);
                    await using var import = await c.BeginTextImportAsync($"COPY {Quote(table)} FROM STDIN (FORMAT csv)", ct);
                    await import.WriteAsync(Encoding.UTF8.GetString(payload));
                    await import.FlushAsync(ct);
                }
            }
            return new BackupResult("restore", sequenced.Count, rows, 0);
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { }
        }
    }

    private static async Task<string?> ReadHeaderAsync(Stream s, CancellationToken ct)
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        while (true)
        {
            var n = await s.ReadAsync(one.AsMemory(0, 1), ct);
            if (n == 0) return bytes.Count == 0 ? null : Encoding.UTF8.GetString(bytes.ToArray());
            if (one[0] == (byte)'\n') return Encoding.UTF8.GetString(bytes.ToArray());
            bytes.Add(one[0]);
            if (bytes.Count > 512) throw new InvalidDataException("A table header line is too long; this is not a LedgerHub backup.");
        }
    }

    /// <summary>Every base table, parents before children, from the foreign keys the database reports.</summary>
    private static async Task<List<string>> LoadOrderAsync(NpgsqlConnection c)
    {
        var tables = await TablesAsync(c);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            select conrelid::regclass::text as child, confrelid::regclass::text as parent
            from pg_constraint where contype = 'f'
            """;
        var edges = new List<(string Child, string Parent)>();
        await using (var r = await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync())
                edges.Add((r.GetString(0), r.GetString(1)));

        var ordered = new List<string>();
        var seen = new HashSet<string>();
        void Visit(string t, HashSet<string> path)
        {
            if (seen.Contains(t) || !tables.Contains(t) || path.Contains(t)) return;
            path.Add(t);
            foreach (var e in edges.Where(e => e.Child == t && e.Parent != t)) Visit(e.Parent, path);
            path.Remove(t);
            if (seen.Add(t)) ordered.Add(t);
        }
        foreach (var t in tables) Visit(t, new HashSet<string>());
        return ordered;
    }

    private static string Quote(string qualified)
    {
        var parts = qualified.Split('.');
        return string.Join(".", parts.Select(p => "\"" + p.Replace("\"", "\"\"") + "\""));
    }
}

/// <summary>
/// LH-148: the backup is encrypted before it leaves the process, in 1 MB chunks so a large dump never has to
/// sit in memory whole. Each chunk carries its own nonce and tag: [len:4][nonce:12][ciphertext][tag:16].
/// </summary>
public static class BackupCipher
{
    private const int ChunkSize = 1024 * 1024;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    public static async Task EncryptAsync(byte[] key, Stream plain, Stream cipher, CancellationToken ct = default)
    {
        if (key.Length != 32) throw new ArgumentException("The backup key must be 32 bytes.", nameof(key));
        var buffer = new byte[ChunkSize];
        while (true)
        {
            var read = await plain.ReadAsync(buffer.AsMemory(0, ChunkSize), ct);
            if (read == 0) break;
            var nonce = RandomNumberGenerator.GetBytes(NonceSize);
            var plainChunk = buffer.AsSpan(0, read);
            var outChunk = new byte[read];
            var tag = new byte[TagSize];
            using (var gcm = new AesGcm(key, TagSize))
                gcm.Encrypt(nonce, plainChunk, outChunk, tag);
            var length = BitConverter.GetBytes(read);
            await cipher.WriteAsync(length, ct);
            await cipher.WriteAsync(nonce, ct);
            await cipher.WriteAsync(outChunk, ct);
            await cipher.WriteAsync(tag, ct);
            if (read < ChunkSize) break;
        }
        await cipher.FlushAsync(ct);
    }

    public static async Task DecryptAsync(byte[] key, Stream cipher, Stream plain, CancellationToken ct = default)
    {
        if (key.Length != 32) throw new ArgumentException("The backup key must be 32 bytes.", nameof(key));
        var lenBuffer = new byte[4];
        while (true)
        {
            var got = await ReadFullAsync(cipher, lenBuffer, ct);
            if (got == 0) break;
            if (got != 4) throw new InvalidDataException("The encrypted backup ends in the middle of a chunk header.");
            var length = BitConverter.ToInt32(lenBuffer);
            if (length is <= 0 or > ChunkSize) throw new InvalidDataException("The encrypted backup has an impossible chunk length.");
            var nonce = new byte[NonceSize];
            if (await ReadFullAsync(cipher, nonce, ct) != NonceSize) throw new InvalidDataException("The encrypted backup ends in the middle of a chunk.");
            var cipherText = new byte[length];
            if (await ReadFullAsync(cipher, cipherText, ct) != length) throw new InvalidDataException("The encrypted backup ends in the middle of a chunk.");
            var tag = new byte[TagSize];
            if (await ReadFullAsync(cipher, tag, ct) != TagSize) throw new InvalidDataException("The encrypted backup ends in the middle of a chunk.");
            var outChunk = new byte[length];
            using var gcm = new AesGcm(key, TagSize);
            gcm.Decrypt(nonce, cipherText, tag, outChunk);
            await plain.WriteAsync(outChunk, ct);
        }
        await plain.FlushAsync(ct);
    }

    private static async Task<int> ReadFullAsync(Stream s, byte[] buffer, CancellationToken ct)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await s.ReadAsync(buffer.AsMemory(read, buffer.Length - read), ct);
            if (n == 0) break;
            read += n;
        }
        return read;
    }
}
