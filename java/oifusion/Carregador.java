package oifusion;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.util.Log;
import android.view.Gravity;
import android.view.ViewGroup;
import android.widget.FrameLayout;
import android.widget.TextView;
import java.io.BufferedInputStream;
import java.io.BufferedReader;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.util.zip.ZipEntry;
import java.util.zip.ZipInputStream;

/**
 * Chamado pela tela do Unity: antes de o jogo carregar (preparar) e depois de a
 * tela existir (mostrar). Nenhuma falha daqui pode impedir o jogo de abrir.
 */
public final class Carregador implements Runnable {
    private static final String VERSAO = "1.0.8";
    private static final int INTERVALO = 250;
    private static final int TEMPO_NA_TELA = 6000;
    private static final int LIMITE_DO_ADIANTO = 60; // segundos; o normal vai de 4 a 15
    // Os mesmos numeros de oifusion.c.
    private static final int MOD_LIGADO = 2, MOD_FALHOU = -2;

    private static boolean ligado;
    private static volatile int copiados = -1; // -1 = nao precisou copiar nada
    private static volatile int total;
    private static volatile String erroDosArquivos;

    private final Activity tela;
    private final Handler relogio = new Handler(Looper.getMainLooper());
    private TextView aviso;

    private Carregador(Activity tela) {
        this.tela = tela;
    }

    private static native boolean iniciar(String arquivoDeLog);
    private static native void arquivosProntos(String dlls, String nativas, String dados);
    private static native void registra(String texto);
    private static native int estado();
    private static native int quadros();
    private static native boolean adiantando();

    public static void preparar(Activity tela) {
        try {
            escolherGraficos(tela.getIntent());
            File pasta = tela.getExternalFilesDir(null);
            System.loadLibrary("oifusion");
            ligado = iniciar(pasta == null ? null : new File(pasta, "oi-fusion.log").getPath());
            if (!ligado) return;
            final Context app = tela.getApplicationContext();
            new Thread(new Runnable() {
                @Override
                public void run() {
                    prepararArquivos(app);
                    vigiar(app);
                }
            }, "fusion-arquivos").start();
        } catch (Throwable erro) {
            Log.e("OiFusion", "O jogo segue sem o mod", erro);
        }
    }

    /** Emulador de PC: o Vulkan deles fica sem memoria com as texturas deste jogo, entao vai de OpenGL. */
    private static void escolherGraficos(Intent pedido) {
        if (pedido != null && pedido.getStringExtra("unity") == null && Build.SUPPORTED_ABIS[0].startsWith("x86"))
            pedido.putExtra("unity", "-force-gles30");
    }

    public static void mostrar(Activity tela) {
        if (ligado) new Carregador(tela).run();
    }

    // ------------------------------------------------------------ arquivos

    /** O .NET abre as DLLs por caminho, entao elas saem do APK na primeira vez de cada versao. */
    private static void prepararArquivos(Context app) {
        try {
            // Precisa ser pelo Java: e assim que a parte de TLS do .NET recebe a maquina virtual do Android.
            System.loadLibrary("System.Security.Cryptography.Native.Android");
            File casa = new File(app.getFilesDir(), "fusion");
            String id;
            try (BufferedReader r = new BufferedReader(new InputStreamReader(app.getAssets().open("fusion/id.txt"), "UTF-8"))) {
                id = r.readLine().trim();
                total = Integer.parseInt(r.readLine().trim());
            }
            File dlls = new File(casa, "dlls-" + id);
            if (!dlls.isDirectory()) {
                File[] velhas = casa.listFiles();
                if (velhas != null) for (File f : velhas) if (f.getName().startsWith("dlls-")) apagar(f);
                long inicio = System.currentTimeMillis();
                copiados = 0;
                File obra = new File(casa, "dlls-obra");
                extrair(app, obra);
                if (!obra.renameTo(dlls)) throw new IOException("nao renomeei " + obra);
                new File(casa, "dados/ligando").delete(); // quedas da versao anterior nao contam para esta
                registra("Arquivos do mod copiados em " + (System.currentTimeMillis() - inicio) + " ms.");
            }
            File dados = new File(casa, "dados");
            if (!dados.isDirectory() && !dados.mkdirs()) throw new IOException("nao criei " + dados);
            arquivosProntos(dlls.getPath(), app.getApplicationInfo().nativeLibraryDir, dados.getPath());
        } catch (Throwable erro) {
            Log.e("OiFusion", "Arquivos do mod", erro);
            registra("Nao preparei os arquivos do mod; o jogo segue sem ele: " + erro);
            boolean semEspaco = app.getFilesDir().getUsableSpace() < 200L << 20;
            erroDosArquivos = semEspaco ? "Sem espa\u00e7o: libere uns 300 MB e abra de novo" : "O mod n\u00e3o abriu, o jogo segue sem ele";
        }
    }

    /**
     * Uma vez, em teste, a thread que adianta o mod entrou em laco e o jogo ficou parado esperando por ela.
     * A tela do Android tambem para nessa hora, entao so outra thread consegue agir: abre o jogo de novo.
     * A marca "ligando" ja esta gravada, e com ela o mod liga pelo caminho simples, sem adiantar nada.
     */
    private static void vigiar(Context app) {
        try {
            // Conta voltas e nao o relogio, para o tempo em segundo plano nao valer. O jogo pode ainda nem ter comecado.
            int presos = 0;
            for (int i = 0; i < 600 && quadros() == 0 || adiantando(); i++) {
                Thread.sleep(1000);
                presos = adiantando() ? presos + 1 : 0;
                if (presos < LIMITE_DO_ADIANTO) continue;
                registra("O mod parou ao adiantar. Abrindo o jogo de novo, sem adiantar.");
                Intent abrir = app.getPackageManager().getLaunchIntentForPackage(app.getPackageName());
                if (abrir != null) app.startActivity(Intent.makeRestartActivityTask(abrir.getComponent()));
                android.os.Process.killProcess(android.os.Process.myPid());
            }
        } catch (Throwable erro) {
            Log.e("OiFusion", "Vigia do mod", erro);
        }
    }

    private static void extrair(Context app, File destino) throws IOException {
        if (!destino.mkdirs() && !destino.isDirectory()) throw new IOException("nao criei " + destino);
        byte[] b = new byte[1 << 16];
        try (InputStream bruto = app.getAssets().open("fusion/dlls.zip");
             ZipInputStream zip = new ZipInputStream(new BufferedInputStream(bruto, 1 << 16))) {
            for (ZipEntry e; (e = zip.getNextEntry()) != null; copiados++) {
                try (OutputStream saida = new FileOutputStream(new File(destino, new File(e.getName()).getName()))) {
                    for (int n; (n = zip.read(b)) > 0; ) saida.write(b, 0, n);
                }
            }
        }
        if (copiados != total) throw new IOException("vieram " + copiados + " arquivos de " + total);
    }

    private static void apagar(File f) {
        File[] dentro = f.listFiles();
        if (dentro != null) for (File x : dentro) apagar(x);
        f.delete();
    }

    // --------------------------------------------------------------- aviso

    /** Mostra em que pe esta o mod ate ele ligar, ou falhar, e some sozinho. */
    @Override
    public void run() {
        try {
            if (tela.isFinishing()) return;
            int e = estado();
            if (e == MOD_LIGADO) { acabar("\uD83C\uDF3B  Fusion " + VERSAO + "  \u2022  mod ligado", 0xE62E7D32); return; }
            if (erroDosArquivos != null) { acabar(erroDosArquivos, 0xE6A33B20); return; }
            if (e == MOD_FALHOU) { acabar("O mod n\u00e3o ligou, o jogo segue sem ele", 0xE6A33B20); return; }
            if (e < 0) return;
            if (copiados >= 0 && copiados < total)
                dizer("Preparando o mod, s\u00f3 na primeira vez: " + copiados * 100 / Math.max(1, total) + "%", 0xE65D4037);
            else if (quadros() > 0)
                dizer("Ligando o mod...", 0xE65D4037);
            relogio.postDelayed(this, INTERVALO);
        } catch (Throwable erro) {
            Log.e("OiFusion", "Nao consegui mostrar o aviso", erro);
        }
    }

    private void acabar(String texto, int cor) {
        dizer(texto, cor);
        relogio.postDelayed(new Runnable() {
            @Override
            public void run() {
                ViewGroup pai = (ViewGroup) aviso.getParent();
                if (pai != null) pai.removeView(aviso);
            }
        }, TEMPO_NA_TELA);
    }

    private void dizer(String texto, int cor) {
        float dp = tela.getResources().getDisplayMetrics().density;
        if (aviso == null) {
            aviso = new TextView(tela);
            aviso.setTextColor(Color.WHITE);
            aviso.setTextSize(14);
            aviso.setPadding((int) (16 * dp), (int) (8 * dp), (int) (16 * dp), (int) (8 * dp));
            // Sem foco nem clique, para os toques continuarem chegando ao jogo.
            aviso.setClickable(false);
            aviso.setFocusable(false);
            FrameLayout.LayoutParams lugar = new FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT,
                    Gravity.TOP | Gravity.CENTER_HORIZONTAL);
            lugar.topMargin = (int) (16 * dp);
            tela.addContentView(aviso, lugar);
        }
        aviso.setText(texto);
        GradientDrawable fundo = new GradientDrawable();
        fundo.setColor(cor);
        fundo.setCornerRadius(24 * dp);
        fundo.setStroke((int) (2 * dp), 0xFFFFD54F);
        aviso.setBackground(fundo);
    }
}
