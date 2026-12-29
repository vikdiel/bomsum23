using System;
using System.Collections.Generic;
using System.IO;

namespace StoryCycling.WorldGen
{
    // Private app storage. Version refers to the source layout; no generated assets are cached.
    internal sealed class RouteLibrary
    {
        private const int SourceVersion = 1;
        private readonly string root;
        public RouteLibrary(string root) { this.root = root; }

        public Guid Save(Stream input, string fallbackName, double maxKm)
        {
            Directory.CreateDirectory(root);
            Guid id = Guid.NewGuid();
            string stage = Path.Combine(root, ".stage-" + id.ToString("N"));
            Directory.CreateDirectory(stage);
            bool published = false;
            try
            {
                string path = Path.Combine(stage, "route.gpx");
                using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite))
                {
                    var buffer = new byte[16384];
                    int n;
                    while ((n = input.Read(buffer, 0, buffer.Length)) != 0)
                    {
                        if (output.Length + n > GpxImport.MaxFileBytes) throw new InvalidDataException("GPX file is too large (8 MiB maximum).");
                        output.Write(buffer, 0, n);
                    }
                    output.Position = 0;
                    var route = GpxImport.Parse(output, fallbackName, maxKm);
                    using (var metadata = new BinaryWriter(File.Create(Path.Combine(stage, "metadata"))))
                    {
                        metadata.Write(SourceVersion);
                        metadata.Write(route.Name);
                    }
                }
                Directory.Move(stage, Folder(id));
                published = true;
                return id;
            }
            finally
            {
                if (!published)
                {
                    try { Directory.Delete(stage, true); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        public List<Guid> List()
        {
            var entries = new List<Guid>();
            if (!Directory.Exists(root)) return entries;
            foreach (string dir in Directory.EnumerateDirectories(root))
                if (Guid.TryParseExact(Path.GetFileName(dir), "N", out var id))
                    entries.Add(id);
            entries.Sort();
            return entries;
        }

        public (GpxImport route, long bytes) Open(Guid id, double maxKm)
        {
            string folder = Folder(id);
            string name;
            using (var metadata = new BinaryReader(File.OpenRead(Path.Combine(folder, "metadata"))))
            {
                if (metadata.BaseStream.Length > 1024 || metadata.ReadInt32() != SourceVersion)
                    throw new InvalidDataException("Unsupported route library version.");
                name = metadata.ReadString();
            }
            using (var input = File.OpenRead(Path.Combine(folder, "route.gpx")))
                return (GpxImport.Parse(input, name, maxKm), input.Length);
        }

        // Original-GPX-Bytes (für den Weltbau: dieselbe Datei, die der Editor lesen würde).
        public byte[] Source(Guid id) => File.ReadAllBytes(Path.Combine(Folder(id), "route.gpx"));

        private string Folder(Guid id) => Path.Combine(root, id.ToString("N"));
    }
}
