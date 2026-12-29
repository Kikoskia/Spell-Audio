using System;
using System.IO;
using System.Linq;
using System.Text;

static class CatalogTests
{
    static void Check(bool condition, string detail)
    {
        if (!condition) throw new Exception("Falha no teste de catálogo. " + detail);
    }

    static void MustReject(string path, string detail)
    {
        try { new Catalog(path); }
        catch (InvalidDataException) { return; }
        catch (DirectoryNotFoundException) { return; }
        throw new Exception("O catálogo aceitou " + detail + ".");
    }

    // Cada nome tem menos de 128 bytes. Os comprimentos cabem em um único byte Protobuf.
    static void FileEntry(BinaryWriter writer, byte id, string name)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(name);
        writer.Write(new byte[] { 10, (byte)(4 + bytes.Length), 8, id, 18, (byte)bytes.Length });
        writer.Write(bytes);
    }

    static void WriteIndex(string path, string first, string second)
    {
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            // Evento 1080 (exori) com uma referência repetida e uma ausente.
            writer.Write(new byte[] { 18, 13, 8, 184, 8, 50, 8, 8, 1, 8, 1, 8, 2, 8, 3 });
            // Eventos 1123 (exura ico) e 1010 (utevo lux) com um único som.
            writer.Write(new byte[] { 18, 7, 8, 227, 8, 42, 2, 8, 2 });
            writer.Write(new byte[] { 18, 7, 8, 242, 7, 42, 2, 8, 1 });
            FileEntry(writer, 1, first);
            FileEntry(writer, 2, second);
        }
    }

    public static void Run()
    {
        // O caminho de TEMP pode ser longo em ambientes isolados do Windows.
        string root = Path.Combine(Path.GetTempPath(), "SA-" + Guid.NewGuid().ToString("N").Substring(0, 20));
        string packages = Path.Combine(root, "packages");
        string client = Path.Combine(packages, "Tibia");
        string folder = Path.Combine(client, "sounds");
        string manifest = Path.Combine(folder, "catalog-sound.json");
        string name = "sounds-" + new string('a', 64) + ".dat";
        string index = Path.Combine(folder, name);
        string first = "sound-" + new string('b', 64) + ".ogg";
        string second = "sound-" + new string('c', 64) + ".ogg";
        string json = "[{\"type\":\"sounds\",\"file\":\"" + name + "\"}]";

        if (Directory.Exists(root)) throw new IOException("A pasta temporária já existe.");
        Directory.CreateDirectory(root);
        try
        {
            Directory.CreateDirectory(folder);
            MustReject(root, "uma pasta sem catálogo");
            MustReject(@"\\servidor\pasta", "um caminho de rede");
            MustReject(@"..\Tibia", "um caminho relativo");
            File.WriteAllText(manifest, json);
            MustReject(root, "uma instalação sem o índice");
            WriteIndex(index, first, second);
            MustReject(root, "uma instalação sem arquivos de som");

            // Os arquivos de teste têm zero bytes. Este teste não abre o dispositivo de áudio.
            File.WriteAllBytes(Path.Combine(folder, first), new byte[0]);
            File.WriteAllBytes(Path.Combine(folder, second), new byte[0]);
            foreach (string path in new[] { root, packages, client, folder, folder + "\\" })
                Check(new Catalog(path).Folder == folder, "Pasta resolvida incorretamente.");

            var catalog = new Catalog(root);
            Check(catalog.All.Count == 3 && catalog.Words["exori"].Paths.Length == 2,
                "Falha ao filtrar as referências ausentes ou repetidas.");
            var cues = catalog.Match(new[] {
                null, "", "EXORI", "ex0ri!", "Ágata casts: Exura    ICO!", "utevo 1ux.",
                "exori gran", "texto exori", "exura icoo", "exori, tente outra vez"
            });
            Check(cues.Select(c => c.Id).SequenceEqual(new[] { 1080, 1123, 1010 }),
                "A normalização do OCR mudou a magia ou aceitou uma frase incompleta.");

            File.Delete(Path.Combine(folder, second));
            Check(new Catalog(root).Words["exori"].Paths.Length == 1, "Uma variação ausente impediu o uso da outra.");
            File.Copy(index, Path.Combine(client, name));
            File.WriteAllText(manifest, json.Replace(name, "..\\\\" + name));
            MustReject(root, "um índice fora da pasta de sons");
            foreach (string invalid in new[] { "{}", "[", "null", "[]", json.Replace("sounds-", "outro-") })
            {
                File.WriteAllText(manifest, invalid);
                MustReject(root, "um manifesto inválido");
            }

            File.WriteAllText(manifest, json);
            File.Move(Path.Combine(folder, first), Path.Combine(client, first));
            WriteIndex(index, @"..\" + first, second);
            MustReject(root, "um áudio fora da pasta de sons");
            foreach (byte[] invalid in new[] {
                new byte[] { 10, 12, 8 }, new byte[] { 10, 255, 255, 255, 255, 15 },
                new byte[] { 0 }, new byte[] { 13, 8, 1 }, new byte[] { 8, 128 }
            })
            {
                File.WriteAllBytes(index, invalid);
                MustReject(root, "um índice truncado ou inválido");
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
