package oifusion;

import android.app.Activity;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.os.Handler;
import android.os.Looper;
import android.util.Log;
import android.view.Gravity;
import android.view.ViewGroup;
import android.widget.FrameLayout;
import android.widget.TextView;
import java.io.File;

/**
 * Chamado pela tela do Unity: antes de o jogo carregar (preparar) e depois de a
 * tela existir (mostrar). Nenhuma falha daqui pode impedir o jogo de abrir.
 */
public final class Carregador implements Runnable {
    private static final String VERSAO = "0.5.0";
    private static final int INTERVALO = 500;
    private static final int TEMPO_NA_TELA = 6000;
    private static boolean ligado;

    private final Activity tela;
    private final Handler relogio = new Handler(Looper.getMainLooper());

    private Carregador(Activity tela) {
        this.tela = tela;
    }

    private static native boolean iniciar(String arquivoDeLog);
    private static native int estado();
    private static native int quadros();

    public static void preparar(Activity tela) {
        try {
            File pasta = tela.getExternalFilesDir(null);
            System.loadLibrary("oifusion");
            ligado = iniciar(pasta == null ? null : new File(pasta, "oi-fusion.log").getPath());
        } catch (Throwable erro) {
            Log.e("OiFusion", "O jogo segue sem o mod", erro);
        }
    }

    public static void mostrar(Activity tela) {
        if (ligado) new Carregador(tela).run();
    }

    // Espera o primeiro quadro do jogo e entao mostra o aviso uma vez.
    @Override
    public void run() {
        try {
            if (tela.isFinishing() || estado() < 0) return;
            if (quadros() == 0) {
                relogio.postDelayed(this, INTERVALO);
                return;
            }
            mostrarAviso();
        } catch (Throwable erro) {
            Log.e("OiFusion", "Nao consegui mostrar o aviso", erro);
        }
    }

    private void mostrarAviso() {
        float dp = tela.getResources().getDisplayMetrics().density;
        final TextView aviso = new TextView(tela);
        aviso.setText("\uD83C\uDF3B  Oi Fusion " + VERSAO + "  \u2022  mod ligado");
        aviso.setTextColor(Color.WHITE);
        aviso.setTextSize(14);
        aviso.setPadding((int) (16 * dp), (int) (8 * dp), (int) (16 * dp), (int) (8 * dp));
        GradientDrawable fundo = new GradientDrawable();
        fundo.setColor(0xE62E7D32);
        fundo.setCornerRadius(24 * dp);
        fundo.setStroke((int) (2 * dp), 0xFFFFD54F);
        aviso.setBackground(fundo);
        // Sem foco nem clique, para os toques continuarem chegando ao jogo.
        aviso.setClickable(false);
        aviso.setFocusable(false);

        FrameLayout.LayoutParams lugar = new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT,
                Gravity.TOP | Gravity.CENTER_HORIZONTAL);
        lugar.topMargin = (int) (16 * dp);
        tela.addContentView(aviso, lugar);

        aviso.setAlpha(0f);
        aviso.animate().alpha(1f).setDuration(400).start();
        relogio.postDelayed(new Runnable() {
            @Override
            public void run() {
                ViewGroup pai = (ViewGroup) aviso.getParent();
                if (pai != null) pai.removeView(aviso);
            }
        }, TEMPO_NA_TELA);
    }
}
