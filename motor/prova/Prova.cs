using System;using System.Runtime.InteropServices;using System.Diagnostics;using HarmonyLib;using Il2CppInterop.Runtime.Injection;using Il2CppInterop.Runtime;
public static class Prova{ static int ruim; static void C(string n,Func<object> f,Func<object,bool> ok){var t=Stopwatch.StartNew();try{var r=f();bool b=ok(r);if(!b)ruim++;Fusion.Registro.Escrever($"{(b?"ok":"FALHA")} {n}: {r} ({t.ElapsedMilliseconds} ms)");}catch(Exception e){ruim++;Fusion.Registro.Escrever($"FALHA {n}: {e}");}}
 [DllImport("liboifusion.so")] static extern void oi_arma();
 public static int Ligar(IntPtr p){ var t=Stopwatch.StartNew(); Fusion.Ligacao.Preparar(Marshal.PtrToStringUTF8(p)); Fusion.Registro.Escrever($"preparado em {t.ElapsedMilliseconds} ms");
 C("texto do il2cpp",()=>IL2CPP.Il2CppStringToManaged(IL2CPP.ManagedStringToIl2Cpp("ação")),r=>(string)r=="ação");
 C("chamar método do jogo",()=>Core.Lawnf.Before("a：b","："),r=>(string)r=="a");
 C("Harmony no método do jogo",()=>{var h=new Harmony("t");h.Patch(AccessTools.Method(typeof(Core.Lawnf),"Before",new[]{typeof(string),typeof(string)}),new HarmonyMethod(typeof(Prova),nameof(Antes)),new HarmonyMethod(typeof(Prova),nameof(Depois)));return Core.Lawnf.Before("a：b","：")+"/"+visto;},r=>(string)r=="[a]/a：b");
 C("registrar classe",()=>{ClassInjector.RegisterTypeInIl2Cpp<Minha>();return Il2CppType.Of<Minha>().FullName;},r=>(string)r=="Minha");
 oi_arma(); C("registrar MonoBehaviour",()=>{ClassInjector.RegisterTypeInIl2Cpp<Comp>();return Il2CppType.Of<Comp>().BaseType.FullName;},r=>(string)r=="UnityEngine.MonoBehaviour");
 C("objeto de classe nova",()=>{var m=new Minha();m.n=5;return m.Dobro();},r=>(int)r==10);
 C("lista do il2cpp",()=>{var l=new Il2CppSystem.Collections.Generic.List<int>();for(int i=0;i<100;i++)l.Add(i);int s=0;foreach(var i in l)s+=i;return s;},r=>(int)r==4950);
 C("delegado para o jogo",()=>{int v=0;Il2CppSystem.Action a=(Action)(()=>v=7);a.Invoke();return v;},r=>(int)r==7);
 C("erro do il2cpp vira exceção",()=>{try{new Il2CppSystem.Collections.Generic.List<int>()[3].ToString();return "não";}catch(Exception e){return e.GetType().Name;}},r=>(string)r=="Il2CppException"||(string)r=="ArgumentOutOfRangeException");
 return ruim;}
 static string visto; static void Antes(string __0){visto=__0;} static void Depois(ref string __result){__result="["+__result+"]";}
}
public class Minha:Il2CppSystem.Object{public Minha(IntPtr p):base(p){} public Minha():base(ClassInjector.DerivedConstructorPointer<Minha>()){ClassInjector.DerivedConstructorBody(this);} public int n; public int Dobro()=>n*2;}
public class Comp:UnityEngine.MonoBehaviour{public Comp(IntPtr p):base(p){} void Update(){}}
