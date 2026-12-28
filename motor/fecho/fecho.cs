// Lista as DLLs de que as raízes precisam, para o APK levar só elas.
// Uso: fecho pasta1:pasta2 Raiz1 Raiz2 ...   (a primeira pasta que tiver o arquivo vence)
using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Reflection.Metadata; using System.Reflection.PortableExecutable;
var pastas = args[0].Split(':');
var fila = new Queue<string>(args.Skip(1)); var vistas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
while (fila.TryDequeue(out var nome))
{
    if (!vistas.Add(nome)) continue;
    var arquivo = pastas.Select(p => Path.Combine(p, nome + ".dll")).FirstOrDefault(File.Exists);
    if (arquivo == null) { Console.Error.WriteLine("não achei " + nome); continue; }
    Console.WriteLine(arquivo);
    using var pe = new PEReader(File.OpenRead(arquivo));
    var m = pe.GetMetadataReader();
    foreach (var r in m.AssemblyReferences) fila.Enqueue(m.GetString(m.GetAssemblyReference(r).Name));
}
