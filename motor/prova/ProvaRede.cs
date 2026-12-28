using System;using System.Collections;using System.Collections.Generic;using System.Diagnostics;using System.Linq;using System.Reflection;using System.Threading;
static class ProvaRede{
 const BindingFlags S=BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
 static Type R,P; static void L(string s)=>Fusion.Registro.Escrever(s);
 static object G(string n)=>R.GetProperty(n,S)?.GetValue(null)??R.GetField(n,S)?.GetValue(null);
 static object C(string n,params object[] a)=>R.GetMethod(n,S).Invoke(null,a);
 static object Pes(ulong n)=>Activator.CreateInstance(P,n); static ulong Num(object p)=>(ulong)P.GetField("Num").GetValue(p);
 static List<string> veio=new(); static int entrou;
 public static void Msg<T>(T de,byte[] d)=>veio.Add($"{Num(de)}:{System.Text.Encoding.UTF8.GetString(d)}"); public static void Mem<T>(T q,bool e)=>veio.Add($"{(e?"+":"-")}{Num(q)}{((bool)G("LeftByChoice")?"q":"")}"); static void Ent()=>entrou++;
 static bool Ate(Func<bool> f,int ms=15000){var t=Stopwatch.StartNew();while(t.ElapsedMilliseconds<ms){C("Tick");if(f())return true;Thread.Sleep(10);}return false;}
 static int ruim; static void Ok(string n,bool b){if(!b)ruim++;L($"{(b?"ok":"FALHA")} {n}  [{string.Join(" ",veio)}]");}
 static string Mems()=>string.Join(",",((IEnumerable)C("Members")).Cast<object>().Select(Num).OrderBy(x=>x));
 public static int Roda(Assembly a,string modo){ R=a.GetType("PvZFuzionMultiplayer.Rede");P=a.GetType("PvZFuzionMultiplayer.Pessoa"); C("Init");
  var ev=R.GetEvent("Received",S);ev.GetAddMethod(true).Invoke(null,new object[]{Delegate.CreateDelegate(ev.EventHandlerType,typeof(ProvaRede).GetMethod("Msg").MakeGenericMethod(P))}); ev=R.GetEvent("MemberChanged",S);ev.GetAddMethod(true).Invoke(null,new object[]{Delegate.CreateDelegate(ev.EventHandlerType,typeof(ProvaRede).GetMethod("Mem").MakeGenericMethod(P))}); R.GetEvent("Entered",S).GetAddMethod(true).Invoke(null,new object[]{(Action)Ent});
  dynamic sala=G("Sala"); var srv="127.0.0.1:18080"; byte[] B(string s)=>System.Text.Encoding.UTF8.GetBytes(s); var arq="/data/dados/codigo.txt";
  if(modo=="host"){ sala.Criar(srv,"Ana <b>","v"); Ok("entrei",Ate(()=>entrou==1)); Ok("sou anfitrião",(bool)G("IsHost")); L("nome "+G("MyName")+" sala "+G("Code")); System.IO.File.WriteAllText(arq,(string)G("Code"));
   Ok("bia chegou",Ate(()=>veio.Contains("+2"),30000)); Ok("membros "+Mems(),Mems()=="1,2"); Ok("oi da bia",Ate(()=>veio.Contains("2:oi")));
   C("Broadcast",B("todos"),true,Pes(0)); C("Broadcast",B("sem-dois"),true,Pes(2)); C("Send",Pes(2),B("so-dois"),true); Ok("eco",Ate(()=>veio.Contains("2:recebi todos,so-dois"))); Ok("ping "+C("PingTo",Pes(2)),Ate(()=>(int)C("PingTo",Pes(2))>=0));
   Ok("passar anfitrião",(bool)C("SetHost",Pes(2),true)); Ok("não sou mais",!(bool)G("IsHost")); C("Send",Pes(2),B("agora e voce"),true); Ok("dono no servidor",Ate(()=>Num(G("DonoDaSala"))==2)); Ok("bia saiu por escolha",Ate(()=>veio.Contains("-2q"))); Ok("dono voltou",Ate(()=>Num(G("DonoDaSala"))==1)); C("Leave"); Ok("saí",!(bool)G("InLobby")); }
  else { for(int i=0;i<300&&!System.IO.File.Exists(arq);i++)Thread.Sleep(100); sala.Entrar(srv,System.IO.File.ReadAllText(arq),"Bia","v"); Ok("entrei",Ate(()=>entrou==1)); Ok("não sou anfitriã",!(bool)G("IsHost")&&Num(G("Host"))==1); C("ToHost",B("oi"),true); Ok("mensagens",Ate(()=>veio.Contains("1:so-dois"))); C("ToHost",B("recebi "+string.Join(",",veio.Where(x=>x.StartsWith("1:")).Select(x=>x.Substring(2)))),true); Ok("sou a dona",Ate(()=>veio.Contains("1:agora e voce")&&Num(G("DonoDaSala"))==2)); Ok("viro anfitriã",(bool)C("SetHost",Pes(2),false)&&(bool)G("IsHost")); C("Leave"); Thread.Sleep(1500); }
  return ruim; } }
