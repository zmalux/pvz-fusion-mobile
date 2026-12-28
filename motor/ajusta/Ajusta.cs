// Ajusta o 0Harmony.dll para o Android: AccessTools.Identifiable passa a devolver o próprio método.
// O original pergunta ao MonoMod.Core, que mexe no compilador do .NET e não existe para o Android ARM64.
// Uso: ajusta entrada.dll saida.dll
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

using var dll = AssemblyDefinition.ReadAssembly(args[0]);
var m = dll.MainModule.GetType("HarmonyLib.AccessTools").Methods.Single(x => x.Name == "Identifiable");
m.Body = new MethodBody(m);
var il = m.Body.GetILProcessor();
il.Emit(OpCodes.Ldarg_0);
il.Emit(OpCodes.Ret);
dll.Write(args[1]);
