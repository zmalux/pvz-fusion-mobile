using System;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace FusionOnline;

/// <summary>
/// Janela de criar sala, entrar com código e ver o estado da conexão.
/// No carregamento do mod: ClassInjector.RegisterTypeInIl2Cpp&lt;TelaSala&gt;(); depois TelaSala.Abrir(sala, versao).
/// Toda a tela é feita por código, sem AssetBundle.
/// </summary>
public class TelaSala : MonoBehaviour
{
    const string ChaveServidor = "online.servidor", ChaveNome = "online.nome";
    static readonly Color Fundo = new(0.17f, 0.11f, 0.06f, 0.96f), Campo = new(0.95f, 0.88f, 0.70f, 1f), Botao = new(0.36f, 0.55f, 0.20f, 1f), Creme = new(0.98f, 0.93f, 0.77f, 1f), Tinta = new(0.2f, 0.12f, 0.05f, 1f);

    static TelaSala aberta;
    static TMP_FontAsset fonte;

    SalaOnline sala;
    string versao, aviso = "";
    GameObject menu, dentro;
    TMP_InputField servidor, nome, codigo;
    TextMeshProUGUI estado, titulo, lista;
    float proxima;
    // Guardados para poder desligar os eventos: a sala continua viva depois que a janela fecha.
    Action<string> aoErrar;

    public TelaSala(IntPtr ptr) : base(ptr) { }

    public static bool Aberta => aberta != null;

    public static void Fechar()
    {
        if (aberta != null) Destroy(aberta.gameObject);
        aberta = null;
    }

    /// <summary>Volta para uma sala com o último servidor e nome usados, sem passar pelos campos.</summary>
    public static void EntrarDireto(SalaOnline sala, string versao, string codigo)
    {
        Abrir(sala, versao);
        aberta.codigo.text = codigo;
        aberta.Entrar();
    }

    public static void CopiarConvite(SalaOnline sala) =>
        GUIUtility.systemCopyBuffer = $"Entra na minha sala do PvZ Fusion!\nCódigo {sala.Codigo}\nServidor {PlayerPrefs.GetString(ChaveServidor, "")}";

    /// <summary>Tira o servidor e o código de um convite, ou de um texto que só tenha o endereço.</summary>
    internal static (string servidor, string codigo) LerConvite(string texto)
    {
        texto ??= "";
        var c = Regex.Match(texto, @"C[óo]digo:?\s+([A-Za-z0-9]{4})\b", RegexOptions.IgnoreCase);
        var s = Regex.Match(texto, @"Servidor:?\s+(\S+)", RegexOptions.IgnoreCase);
        if (!s.Success) s = Regex.Match(texto, @"((?:wss?://|https?://)?[a-z0-9-]+\.trycloudflare\.com)", RegexOptions.IgnoreCase);
        return (s.Success ? s.Groups[1].Value : null, c.Success ? c.Groups[1].Value.ToUpperInvariant() : null);
    }

    public static void Abrir(SalaOnline sala, string versao)
    {
        if (aberta != null) return;
        var go = new GameObject("TelaSala");
        DontDestroyOnLoad(go);
        aberta = go.AddComponent<TelaSala>();
        aberta.Montar(sala, versao);
    }

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    void Montar(SalaOnline s, string v)
    {
        sala = s; versao = v;
        var tela = gameObject.AddComponent<Canvas>();
        tela.renderMode = RenderMode.ScreenSpaceOverlay;
        tela.sortingOrder = 30010;
        var escala = gameObject.AddComponent<CanvasScaler>();
        escala.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        escala.referenceResolution = new Vector2(1920f, 1080f);
        escala.matchWidthOrHeight = 1f;
        gameObject.AddComponent<GraphicRaycaster>();

        var escuro = Caixa(transform, Vector2.zero, Vector2.zero, new Color(0f, 0f, 0f, 0.6f)); // também segura os toques no jogo
        escuro.rectTransform.anchorMin = Vector2.zero; escuro.rectTransform.anchorMax = Vector2.one;
        var janela = Caixa(transform, Vector2.zero, new Vector2(1100f, 860f), Fundo).transform;
        Texto(janela, "MULTIPLAYER", 58f, new Vector2(0f, 365f), new Vector2(800f, 80f));
        Tocar(janela, "X", new Vector2(480f, 365f), new Vector2(90f, 90f), () => { if (sala.Estado == EstadoSala.Conectando) sala.Sair(); Fechar(); });
        estado = Texto(janela, "", 32f, new Vector2(0f, -365f), new Vector2(1000f, 90f));

        menu = Grupo(janela);
        nome = CampoDeTexto(menu.transform, "Seu nome", 250f, 24, PlayerPrefs.GetString(ChaveNome, "Jogador"));
        servidor = CampoDeTexto(menu.transform, "Endereço do servidor", 110f, 200, PlayerPrefs.GetString(ChaveServidor, ""));
        Tocar(menu.transform, "Criar Sala", new Vector2(0f, -30f), new Vector2(700f, 100f), Criar);
        Tocar(menu.transform, "Colar convite", new Vector2(190f, -170f), new Vector2(320f, 76f), Colar);
        codigo = CampoDeTexto(menu.transform, "Código da sala", -170f, 4, "", -185f, 330f);
        Tocar(menu.transform, "Entrar na Sala", new Vector2(0f, -285f), new Vector2(700f, 100f), Entrar);

        dentro = Grupo(janela);
        titulo = Texto(dentro.transform, "", 110f, new Vector2(0f, 230f), new Vector2(900f, 150f));
        lista = Texto(dentro.transform, "", 38f, new Vector2(0f, -10f), new Vector2(900f, 330f));
        Tocar(dentro.transform, "Copiar convite", new Vector2(-240f, -265f), new Vector2(440f, 100f), () => { CopiarConvite(sala); aviso = "Convite copiado: cole na conversa com seu amigo"; });
        Tocar(dentro.transform, "Sair da sala", new Vector2(240f, -265f), new Vector2(440f, 100f), () => { aviso = ""; sala.Sair(); });

        aoErrar = m => aviso = m;
        sala.Erro += aoErrar;
        Atualizar();
    }

    void Criar()
    {
        if (!Guardar()) return;
        sala.Criar(servidor.text, nome.text, versao);
    }

    void Entrar()
    {
        if (codigo.text.Trim().Length != 4) { aviso = "O código tem 4 letras"; return; }
        if (!Guardar()) return;
        sala.Entrar(servidor.text, codigo.text, nome.text, versao);
    }

    void Colar()
    {
        var (s, c) = LerConvite(GUIUtility.systemCopyBuffer);
        if (s != null) servidor.text = s;
        if (c != null) codigo.text = c;
        aviso = s == null && c == null ? "Copie primeiro o convite que seu amigo mandou" : "";
    }

    bool Guardar()
    {
        if (sala.Estado != EstadoSala.Fora) return false;
        if (SalaOnline.Endereco(servidor.text) == null) { aviso = "Escreva o endereço do servidor"; return false; }
        aviso = "";
        PlayerPrefs.SetString(ChaveServidor, servidor.text.Trim());
        PlayerPrefs.SetString(ChaveNome, nome.text.Trim());
        PlayerPrefs.Save();
        return true;
    }

    // A sala é atualizada pelo Update do mod (sala.Tick()), não daqui: ela segue viva com a janela fechada.
    void Update()
    {
        if (sala == null || Time.unscaledTime < proxima) return;
        proxima = Time.unscaledTime + 0.2f;
        Atualizar();
    }

    void OnDestroy()
    {
        if (sala != null) sala.Erro -= aoErrar;
        aberta = null;
    }

    void Atualizar()
    {
        bool naSala = sala.Estado is EstadoSala.NaSala or EstadoSala.Reconectando;
        if (menu.activeSelf == naSala) menu.SetActive(!naSala);
        if (dentro.activeSelf != naSala) dentro.SetActive(naSala);
        estado.text = sala.Estado switch
        {
            EstadoSala.Conectando => "Conectando...",
            EstadoSala.Reconectando => "A conexão caiu, voltando...",
            _ when aviso != "" => aviso,
            EstadoSala.NaSala => $"Conectado, {Math.Max(0, sala.MeuPing)} ms",
            _ => "",
        };
        if (!naSala) return;
        titulo.text = sala.Codigo;
        var t = new StringBuilder();
        foreach (var j in sala.Jogadores.Values)
        {
            t.Append(j.Nome);
            if (j.Id == sala.Dono) t.Append(" (anfitrião)");
            if (!j.Ligado) t.Append(" caiu, esperando voltar");
            t.Append('\n');
        }
        lista.text = t.ToString();
    }

    static TMP_FontAsset Fonte()
    {
        if (fonte != null) return fonte;
        foreach (var f in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
            if (f.name.StartsWith("fzcq")) return fonte = f; // a fonte do jogo
        var algum = FindObjectOfType<TextMeshProUGUI>();
        return fonte = algum != null ? algum.font : null;
    }

    static GameObject Grupo(Transform pai)
    {
        var rt = new GameObject("grupo").AddComponent<RectTransform>();
        rt.SetParent(pai, false);
        return rt.gameObject;
    }

    static Image Caixa(Transform pai, Vector2 pos, Vector2 tam, Color cor)
    {
        var i = new GameObject("caixa").AddComponent<Image>();
        i.rectTransform.SetParent(pai, false);
        i.rectTransform.anchoredPosition = pos;
        i.rectTransform.sizeDelta = tam;
        i.color = cor;
        return i;
    }

    static TextMeshProUGUI Texto(Transform pai, string texto, float tamanho, Vector2 pos, Vector2 tam)
    {
        var t = new GameObject("texto").AddComponent<TextMeshProUGUI>();
        t.rectTransform.SetParent(pai, false);
        t.rectTransform.anchoredPosition = pos;
        t.rectTransform.sizeDelta = tam;
        var f = Fonte();
        if (f != null) t.font = f;
        t.richText = false; // o nome dos outros não vira formatação
        t.fontSize = tamanho;
        t.color = Creme;
        t.alignment = TextAlignmentOptions.Center;
        t.raycastTarget = false;
        t.text = texto;
        return t;
    }

    static void Tocar(Transform pai, string texto, Vector2 pos, Vector2 tam, Action acao)
    {
        var c = Caixa(pai, pos, tam, Botao);
        c.gameObject.AddComponent<Button>().onClick.AddListener(acao);
        Texto(c.transform, texto, 42f, Vector2.zero, tam);
    }

    internal static TMP_InputField CampoDeTexto(Transform pai, string rotulo, float y, int limite, string valor, float x = 0f, float largura = 700f)
    {
        if (rotulo != "") Texto(pai, rotulo, 30f, new Vector2(x, y + 62f), new Vector2(largura, 44f));
        var c = Caixa(pai, new Vector2(x, y), new Vector2(largura, 76f), Campo);
        var area = new GameObject("area").AddComponent<RectTransform>();
        area.SetParent(c.transform, false);
        area.sizeDelta = new Vector2(largura - 40f, 70f);
        area.gameObject.AddComponent<RectMask2D>();
        var t = Texto(area, "", 40f, Vector2.zero, new Vector2(largura - 40f, 70f));
        t.color = Tinta;
        t.enableWordWrapping = false;

        // Desligado enquanto monta: o OnEnable do campo precisa do textComponent já no lugar.
        c.gameObject.SetActive(false);
        var campo = c.gameObject.AddComponent<TMP_InputField>();
        campo.textViewport = area;
        campo.textComponent = t;
        campo.targetGraphic = c;
        campo.characterLimit = limite;
        campo.lineType = TMP_InputField.LineType.SingleLine;
        campo.text = valor;
        c.gameObject.SetActive(true); // no Android, tocar no campo abre o teclado do sistema
        return campo;
    }
}
