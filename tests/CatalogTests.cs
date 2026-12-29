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

    static readonly string Ambient = "sound-" + new string('e', 64) + ".ogg";
    static readonly string Item = "sound-" + new string('f', 64) + ".ogg";

    // Cada nome tem menos de 128 bytes. Os comprimentos cabem em um único byte Protobuf.
    static void FileEntry(BinaryWriter writer, byte id, string name)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(name);
        writer.Write(new byte[] { 10, (byte)(4 + bytes.Length), 8, id, 18, (byte)bytes.Length });
        writer.Write(bytes);
    }

    static void WriteIndex(string path, string first, string second, string song = null)
    {
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            // Evento 1080 (exori) com uma referência repetida e uma ausente.
            writer.Write(new byte[] { 18, 13, 8, 184, 8, 50, 8, 8, 1, 8, 1, 8, 2, 8, 3 });
            // Eventos 1123 (exura ico) e 1010 (utevo lux) com um único som.
            writer.Write(new byte[] { 18, 7, 8, 227, 8, 42, 2, 8, 2 });
            writer.Write(new byte[] { 18, 7, 8, 242, 7, 42, 2, 8, 1 });
            if (song != null)
            {
                // IDs compactados de um ataque com uma referência cruzada para uma música.
                writer.Write(new byte[] { 18, 8, 8, 3, 50, 4, 10, 2, 2, 4 });
                // Duas faixas apontam para o mesmo arquivo. A terceira não está instalada.
                writer.Write(new byte[] { 42, 6, 8, 7, 16, 4, 24, 3 });
                writer.Write(new byte[] { 42, 6, 8, 8, 16, 4, 24, 1 });
                writer.Write(new byte[] { 42, 6, 8, 9, 16, 5, 24, 2 });
                FileEntry(writer, 4, song);
                // Os sons de ambiente e de item não precisam ter um evento associado.
                writer.Write(new byte[] { 26, 4, 8, 3, 16, 6 });
                writer.Write(new byte[] { 34, 10, 8, 8, 16, 9, 26, 4, 8, 1, 16, 7 });
                FileEntry(writer, 6, Ambient);
                FileEntry(writer, 7, Item);
            }
            FileEntry(writer, 1, first);
            FileEntry(writer, 2, second);
        }
    }

    public static void Run()
    {
        // O caminho de TEMP pode ser longo em ambientes isolados do Windows.
        string root = Path.Combine(Path.GetTempPath(), "SA áudio " + Guid.NewGuid().ToString("N").Substring(0, 16));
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
            MustReject(root + ":teste", "um fluxo alternativo de dados");
            MustReject(root + "*", "um caminho com curinga");
            File.WriteAllText(manifest, json);
            MustReject(root, "uma instalação sem o índice");
            WriteIndex(index, first, second);
            MustReject(root, "uma instalação sem arquivos de som");

            // Os arquivos de teste têm zero bytes. Este teste não abre o dispositivo de áudio.
            File.WriteAllBytes(Path.Combine(folder, first), new byte[0]);
            string localSecond = Path.Combine(folder, second.ToUpperInvariant());
            File.WriteAllBytes(localSecond, new byte[0]);
            // Uma atualização pode deixar no manifesto uma entrada antiga, já removida.
            string previous = json.Replace(new string('a', 64), new string('0', 64));
            File.WriteAllText(manifest, previous.TrimEnd(']') + "," + json.TrimStart('['), Encoding.UTF8);
            foreach (string path in new[] { root, packages, client, folder, folder + "\\" })
                Check(new Catalog(path).Folder == folder, "Pasta resolvida incorretamente.");

            var catalog = new Catalog(root);
            Check(catalog.All.Count == 3 && catalog.Words["exori"].Paths.Length == 2,
                "Falha ao filtrar as referências ausentes ou repetidas.");
            Check(catalog.Music.Length == 0, "Um arquivo de efeito entrou na trilha sonora.");
            var cues = catalog.Match(new[] {
                null, "", "EXORI", "ex0ri!", "Ágata casts: Exura    ICO!", "utevo 1ux.",
                "exori gran", "texto exori", "exura icoo", "exori, tente outra vez"
            });
            Check(cues.Select(c => c.Id).SequenceEqual(new[] { 1080, 1123, 1010 }),
                "A normalização do OCR mudou a magia ou aceitou uma frase incompleta.");
            Check(catalog.Match(new[] { "texto: Ana casts: exori", "exori falso", "exori gran" }).Count == 0,
                "Uma citação ou parte de uma frase disparou uma magia.");
            Check(catalog.Match(new[] { "  Ágata casts:  Exura\tICO!  " }).Single().Id == 1123,
                "A leitura ignorou um nome acentuado ou os espaços entre as palavras.");

            string song = "sound-" + new string('d', 64) + ".ogg";
            File.WriteAllBytes(Path.Combine(folder, song), new byte[0]);
            File.WriteAllBytes(Path.Combine(folder, Ambient), new byte[0]);
            File.WriteAllBytes(Path.Combine(folder, Item), new byte[0]);
            WriteIndex(index, first, second, song);
            catalog = new Catalog(root);
            SceneTests.Run(catalog, root);
            Check(catalog.All.Count == 3 && catalog.Effects.Count == 4 &&
                catalog.Effects[3].Paths.SequenceEqual(new[] { localSecond }),
                "Os efeitos, as magias e as músicas não foram separados corretamente.");
            Check(catalog.Music.SequenceEqual(new[] { Path.Combine(folder, song) }),
                "A trilha sonora contém faixas ausentes ou repetidas.");
            int position;
            Check(catalog.TrackId(0) == 7 && catalog.TryTrack(8, out position) && position == 0 &&
                !catalog.TryTrack(9, out position) && catalog.Ambients[3] == 6,
                "O catálogo confundiu o número da faixa, o arquivo ou o ambiente.");
            Check(catalog.LocalClips.Count == 4 && !catalog.LocalClips.ContainsKey(4) &&
                catalog.LocalClips[6] == Path.Combine(folder, Ambient) &&
                catalog.LocalClips[7] == Path.Combine(folder, Item),
                "O índice de arquivos locais misturou IDs de itens, músicas ou ambientes.");
            var rules = new Events();
            rules.Parse(catalog, new[] { "3|Training started", "arquivo:6|Entered the forest" });
            rules.Observe(new string[0], 0);
            Check(rules.Observe(new[] { "15:00 Training started.", "15:01 Entered the forest!" }, 1)
                .SequenceEqual(new[] { 3, -6 }), "As regras locais não foram aplicadas.");
            bool rejected = false;
            try { rules.Parse(catalog, new[] { "arquivo:4|Music" }); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "O editor de regras aceitou música como efeito.");
            var region = new Events();
            region.Parse(catalog, new[] {
                "musica:7|Welcome to Thais", "ambiente:3|Welcome to Thais",
                "música:0|You are leaving Thais", "musica:8|You have entered a building"
            });
            region.Configure(catalog, "Exemplo", false);
            region.Notices(new string[0], 0);
            region.Observe(new string[0], 0);
            Check(region.MusicIndex == -1 &&
                region.Notices(new[] { "Welcome to Thais!" }, 1).SequenceEqual(new[] { -6 }) &&
                region.MusicIndex == 0, "A entrada na região não selecionou o ambiente e a faixa.");
            Check(region.Observe(new[] { "14:00 You are leaving Thais." }, 2).Count == 0 &&
                region.MusicIndex == -1, "A regra de saída não retomou a seleção aleatória.");
            Check(region.Observe(new[] { "14:01 You have entered a building." }, 3, false).Count == 0 &&
                region.MusicIndex == -1, "Uma leitura antiga trocou a música.");
            region.Observe(new[] { "14:02 You have entered a building." }, 4);
            Check(region.MusicIndex == 0, "Uma regra exclusiva de música falhou.");
            region.Reset();
            Check(region.Notices(new[] { "You are leaving Thais" }, 6).Count == 0 && region.MusicIndex == 0,
                "A retomada trocou a faixa com base em um aviso antigo.");
            foreach (string invalid in new[] {
                "musica:9|Entrada", "ambiente:7|Floresta", "arquivo:4|Música", "musica:-1|Saída",
                "musica:7|Welcome to Thais", "3|Welcome to Thais", "link:1|Teste", "0|Avanço"
            })
            {
                bool refused = false;
                try { region.Parse(catalog, new[] { invalid }); }
                catch (InvalidDataException) { refused = true; }
                Check(refused, "Uma regra local inválida foi aceita.");
            }
            rejected = false;
            try { rules.Parse(catalog, new[] { "# comentário", "", "3| training  STARTED!" }); }
            catch (InvalidDataException error) { rejected = error.Message.Contains("linha 3 "); }
            Check(rejected, "Faltou o número da linha com a frase duplicada.");

            File.Delete(localSecond);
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
            // Manter a parte válida evita um falso positivo por falta de magias no índice.
            byte[] valid = File.ReadAllBytes(index);
            foreach (byte[] corrupt in new[] {
                new byte[] { 10, 12, 8 }, new byte[] { 10, 255, 255, 255, 255, 15 },
                new byte[] { 0 }, new byte[] { 13, 8, 1 }, new byte[] { 8, 128 },
                new byte[] { 18, 7, 8, 4, 50, 3, 10, 1, 128 }, // ID compactado incompleto
                new byte[] { 42, 4, 8, 7, 16, 1 }             // ID de música conflitante
            })
            {
                File.WriteAllBytes(index, valid.Concat(corrupt).ToArray());
                MustReject(root, "um índice truncado ou inválido");
            }
            File.Move(Path.Combine(folder, first), Path.Combine(client, first));
            WriteIndex(index, @"..\" + first, second);
            MustReject(root, "um áudio fora da pasta de sons");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
