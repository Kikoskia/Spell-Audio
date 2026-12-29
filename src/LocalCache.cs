using System;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

// Este caminho só atende aos efeitos do catálogo. As músicas usam Music.cs.
// Nenhuma operação de arquivo ocorre no callback do mixer.
sealed partial class SoundBus
{
    readonly string testCache;
    LocalCache disk;

    public SoundBus() { }
    internal SoundBus(string isolatedCache) { testCache = isolatedCache; }

    internal int Restored { get { return disk == null ? 0 : disk.Restored; } }
    internal int Written { get { return disk == null ? 0 : disk.Saved; } }

    struct Loaded
    {
        public Clip Sound;
        public byte[] SaveKey;
    }

    async Task<Loaded> GetClip(string path, CancellationToken cancel, Pcm.Decoder decoder)
    {
        cancel.ThrowIfCancellationRequested();
        // A origem é sempre obrigatória. A chave e a decodificação usam exatamente os mesmos bytes.
        byte[] ogg = Pcm.ReadOgg(path);
        byte[] key = null;
        if (disk != null)
        {
            Clip cached = disk.Read(ogg, out key, decoder);
            if (cached != null) return new Loaded { Sound = cached };
        }
        var clip = new Clip(await decoder.Decode(ogg, cancel).ConfigureAwait(false));
        cancel.ThrowIfCancellationRequested();
        return new Loaded { Sound = clip, SaveKey = key };
    }

    sealed class LocalCache
    {
        // Formato v1, PCM16 estéreo a 48 kHz. Cabeçalho com versão, posição do
        // primeiro sinal e SHA-256 do Ogg. O resumo final inclui cabeçalho e PCM.
        const int Magic = 0x31434153, Header = 40, Digest = 32;
        const int MaxPayload = 120 * Pcm.Rate * Pcm.Channels * sizeof(short);
        const long Reserve = 512L * MiB, Limit = 1024L * MiB;
        readonly string folder;
        readonly DriveInfo drive;
        readonly object writes = new object();
        long used;
        int restored, saved;
        public int Restored { get { return Volatile.Read(ref restored); } }
        public int Saved { get { return Volatile.Read(ref saved); } }
        public volatile bool Limited;

        public LocalCache(string custom)
        {
            try
            {
                string root = custom ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(root) || !Path.IsPathRooted(root) || root.StartsWith(@"\\", StringComparison.Ordinal))
                    throw new IOException();
                var directory = new DirectoryInfo(Path.Combine(root, "SpellAudio", "cache-v1"));
                drive = new DriveInfo(directory.Root.FullName);
                if (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable)
                    throw new IOException();
                var chain = new Stack<DirectoryInfo>();
                for (var dir = directory; dir != null; dir = dir.Parent) chain.Push(dir);
                foreach (var dir in chain)
                {
                    if (!dir.Exists) dir.Create();
                    dir.Refresh();
                    if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException();
                }
                foreach (var file in directory.EnumerateFiles("*.sac"))
                {
                    if ((file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    used += file.Length;
                    if (used >= Limit) break;
                }
                folder = directory.FullName;
            }
            catch (Exception) { Limited = true; }
        }

        string Entry(byte[] key)
        {
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                throw new IOException();
            return Path.Combine(folder, BitConverter.ToString(key).Replace("-", "") + ".sac");
        }

        static byte[] Hash(byte[] data, int length)
        {
            using (var sha = new SHA256Cng()) return sha.ComputeHash(data, 0, length);
        }

        static bool Equal(byte[] data, int offset, byte[] expected)
        {
            for (int i = 0; i < expected.Length; i++)
                if (data[offset + i] != expected[i]) return false;
            return true;
        }

        public Clip Read(byte[] ogg, out byte[] key, Pcm.Decoder decoder = null)
        {
            key = null;
            if (folder == null) return null;
            try
            {
                key = Hash(ogg, ogg.Length);
                var info = new FileInfo(Entry(key));
                if (!info.Exists) return null;
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException();
                using (var file = info.OpenRead())
                {
                    long payload = file.Length - Header - Digest;
                    if (payload < 4 || payload > MaxPayload || payload % 4 != 0) return null;
                    int size = (int)payload;
                    int length = Header + size + Digest;
                    var data = decoder == null ? new byte[length] : decoder.Scratch(length);
                    int offset = 0;
                    while (offset < length)
                    {
                        int count = file.Read(data, offset, length - offset);
                        if (count == 0) return null;
                        offset += count;
                    }
                    int first = BitConverter.ToInt32(data, 4);
                    if (BitConverter.ToInt32(data, 0) != Magic || !Equal(data, 8, key) ||
                        first < 0 || first >= size / 2 ||
                        !Equal(data, Header + size, Hash(data, Header + size))) return null;
                    var samples = new short[size / 2];
                    Buffer.BlockCopy(data, Header, samples, 0, size);
                    Interlocked.Increment(ref restored);
                    return new Clip(samples, first);
                }
            }
            catch (Exception) { Limited = true; return null; }
        }

        public void Save(byte[] key, Clip clip, Pcm.Decoder decoder = null)
        {
            if (folder == null) return;
            string temporary = null;
            try
            {
                int size = checked(clip.Samples.Length * sizeof(short));
                if (size < 4 || size > MaxPayload || size % 4 != 0) return;
                int length = Header + size + Digest;
                var data = decoder == null ? new byte[length] : decoder.Scratch(length);
                Buffer.BlockCopy(BitConverter.GetBytes(Magic), 0, data, 0, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(clip.FirstSignal), 0, data, 4, 4);
                Buffer.BlockCopy(key, 0, data, 8, Digest);
                Buffer.BlockCopy(clip.Samples, 0, data, Header, size);
                Buffer.BlockCopy(Hash(data, Header + size), 0, data, Header + size, Digest);
                // Serializa apenas as escritas em disco. Não segura o bloqueio de áudio.
                lock (writes)
                {
                    var info = new FileInfo(Entry(key));
                    if (info.Exists && (info.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException();
                    long oldSize = info.Exists ? info.Length : 0;
                    if (used - oldSize + length > Limit || drive.AvailableFreeSpace < Reserve + length)
                    {
                        Limited = true;
                        return;
                    }
                    string next = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".sac.part");
                    using (var file = new FileStream(next, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        temporary = next;
                        file.Write(data, 0, length);
                    }
                    if (info.Exists) File.Replace(next, info.FullName, null);
                    else File.Move(next, info.FullName);
                    temporary = null;
                    used += length - oldSize;
                    Interlocked.Increment(ref saved);
                }
            }
            catch (Exception) { Limited = true; }
            finally
            {
                if (temporary != null) try { File.Delete(temporary); } catch (Exception) { }
            }
        }
    }
}
