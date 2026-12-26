package io.github.matheusps98.mtlauncher;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.ActivityNotFoundException;
import android.content.ComponentName;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.ActivityInfo;
import android.content.pm.PackageManager;
import android.content.res.Configuration;
import android.graphics.Canvas;
import android.graphics.ColorFilter;
import android.graphics.Insets;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.PixelFormat;
import android.graphics.Typeface;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.RippleDrawable;
import android.content.res.ColorStateList;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.PowerManager;
import android.provider.Settings;
import android.text.InputFilter;
import android.text.InputType;
import android.text.SpannableString;
import android.text.style.ForegroundColorSpan;
import android.view.Gravity;
import android.view.InputDevice;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewGroup;
import android.view.WindowInsets;
import android.view.WindowManager;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

/** Uma tela só: o controle ligado ao celular, o PC que o recebe e o código que apresenta os dois. */
public final class Main extends Activity implements Core.Face {
    static final int ABYSS = 0xFF060A13, PANEL = 0xFF121E35, LIFT = 0xFF1B2B49, LINE = 0xFF2C4069, ICE = 0xFFEAF1FF, FOG = 0xFF9DB0D0, COLD = 0xFF4DB8FF, HOT = 0xFFFF8A2A, OK = 0xFF5FD6A0, WARN = 0xFFFFC44D;

    private static final int FADE = 30000;

    private Core core;
    private Link link;
    private SharedPreferences store;
    private PowerManager power;
    private PowerManager.WakeLock cover; // virado para baixo, a tela apaga de verdade e os botões continuam chegando
    private final Runnable fade = () -> glow(.01f);
    private AlertDialog talk;
    private PadView drawing;
    private TextView padName, padHelp, pcName, pcHelp, note;
    private Button bluetooth, connect, change, hands;
    private Touch touch; // o mouse e o teclado, quando estão na tela
    private EditText code;
    private LinearLayout typing, steady;
    private boolean asking, front;

    @Override protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON); // com a tela apagada, o Android não entrega os botões
        getWindow().setBackgroundDrawable(new ColorDrawable(ABYSS));
        getWindow().setStatusBarColor(ABYSS);
        getWindow().setNavigationBarColor(ABYSS);
        store = getSharedPreferences("mt", MODE_PRIVATE);
        power = getSystemService(PowerManager.class);
        if (power.isWakeLockLevelSupported(PowerManager.PROXIMITY_SCREEN_OFF_WAKE_LOCK)) {
            cover = power.newWakeLock(PowerManager.PROXIMITY_SCREEN_OFF_WAKE_LOCK, "MT Launcher:virado");
            cover.setReferenceCounted(false);
        }
        core = Core.of(this);
        link = core.link;
        core.face = this;
        build();
        if (Build.VERSION.SDK_INT >= 30) getWindow().getDecorView().requestUnbufferedDispatch(InputDevice.SOURCE_CLASS_JOYSTICK); // sem esperar o próximo quadro da tela
    }

    @Override protected void onStart() {
        super.onStart();
        core.open(true);
        show();
    }

    @Override protected void onResume() {
        super.onResume();
        front = true;
        show();
        if (talk == null) ask();
    }

    @Override protected void onPause() {
        super.onPause();
        front = false;
        lamp();
    }

    @Override protected void onStop() {
        super.onStop();
        core.open(false);
    }

    @Override protected void onDestroy() {
        super.onDestroy();
        if (talk != null) talk.dismiss();
        if (core.face == this) core.face = null;
    }

    @Override public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);
        core.focused = focused;
        if (!focused && Reach.it == null) core.release(); // o "soltei" iria para a outra janela
    }

    @Override public boolean dispatchKeyEvent(KeyEvent e) { return core.key(e) || super.dispatchKeyEvent(e); }
    @Override public boolean dispatchGenericMotionEvent(MotionEvent e) { return core.motion(e) || super.dispatchGenericMotionEvent(e); }
    @Override public void moved() { drawing.invalidate(); }

    // ---- continuar ligado

    @Override public boolean dispatchTouchEvent(MotionEvent e) { lamp(); return super.dispatchTouchEvent(e); }

    /** Jogando, a tela quase apaga sozinha, e apaga de vez com o celular virado para baixo. Um toque a acende. */
    private void lamp() {
        boolean play = front && link.on;
        getWindow().getDecorView().removeCallbacks(fade);
        glow(WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE);
        if (play) getWindow().getDecorView().postDelayed(fade, FADE);
        if (cover != null) if (play && touch == null) cover.acquire(); else cover.release();
        if (Build.VERSION.SDK_INT >= 27) setShowWhenLocked(link.on); // bloqueado, o próximo botão acende a tela já aqui
    }

    private void glow(float light) {
        WindowManager.LayoutParams p = getWindow().getAttributes();
        if (p.screenBrightness == light) return;
        p.screenBrightness = light;
        getWindow().setAttributes(p);
    }

    private boolean quiet() { return Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED; }
    /** O APK comum vai sem o serviço: com ele, o Play Protect barra o que vem do navegador. */
    private boolean reaches() {
        try { getPackageManager().getServiceInfo(new ComponentName(this, Reach.class), 0); return true; } catch (PackageManager.NameNotFoundException e) { return false; }
    }

    /** Ligado nos ajustes, mesmo que ainda esteja acordando. */
    private boolean reached() {
        String all = Settings.Secure.getString(getContentResolver(), Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES);
        return Reach.it != null || all != null && all.contains(getPackageName() + "/");
    }

    private boolean limited() { return !power.isIgnoringBatteryOptimizations(getPackageName()); }
    private static boolean samsung() { return Build.MANUFACTURER.equalsIgnoreCase("samsung"); }
    private boolean maker() { return !store.getBoolean("fabricante", false) && (samsung() || Build.MANUFACTURER.equalsIgnoreCase("xiaomi")); }

    /** Uma vez cada, na ordem: a notificação, a bateria, a lista do fabricante e o serviço que lê o controle fora daqui. O que faltar continua na tela. */
    private void ask() {
        if (quiet() && first("notificação")) requestPermissions(new String[] {Manifest.permission.POST_NOTIFICATIONS}, 1);
        else if (limited() && first("bateria")) battery();
        else if (maker() && first("lista")) explain(samsung() ? "Falta um passo no Samsung" : "Falta um passo no Xiaomi", makerHelp(), this::makerList);
        else if (reaches() && !reached() && first("fora")) explain("Usar fora do aplicativo", REACH, this::reach);
    }

    private boolean first(String what) {
        if (store.getBoolean("pediu:" + what, false)) return false;
        store.edit().putBoolean("pediu:" + what, true).apply();
        return true;
    }

    private void explain(String title, String text, Runnable go) {
        talk = new AlertDialog.Builder(this).setTitle(title).setMessage(text).setPositiveButton("Abrir", (d, w) -> go.run()).setNegativeButton("Agora não", null).create();
        talk.setOnDismissListener(d -> { talk = null; if (front) getWindow().getDecorView().postDelayed(() -> { if (front && talk == null) ask(); }, 400); });
        talk.show();
    }

    private static final String REACH = "O Android só entrega os botões do controle à tela aberta. Para jogar com outro aplicativo na frente ou na tela de bloqueio, ligue o MT Launcher em Acessibilidade. Ele lê só o controle.\n\n"
        + "Se o Android disser que a configuração é restrita, abra as informações do aplicativo MT Launcher, toque nos três pontos e em Permitir configurações restritas.";

    private String makerHelp() {
        return samsung() ? "Toque em +, marque MT Launcher e em Adicionar. Assim o Samsung não suspende o aplicativo." : "Ligue o início automático do MT Launcher. Assim o Xiaomi não fecha o aplicativo.";
    }

    private void battery() {
        go(new Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:" + getPackageName())), new Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS));
    }

    private void makerList() {
        store.edit().putBoolean("fabricante", true).apply();
        go(samsung() ? new Intent("com.samsung.android.sm.ACTION_OPEN_CHECKABLE_LISTACTIVITY").setPackage("com.samsung.android.lool").putExtra("activity_type", 2)
            : new Intent().setClassName("com.miui.securitycenter", "com.miui.permcenter.autostart.AutoStartManagementActivity"), new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:" + getPackageName())));
    }

    private void reach() { go(new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS)); }

    /** A primeira destas telas que existir neste aparelho. */
    private void go(Intent... screens) {
        for (Intent i : screens) try { startActivity(i); return; } catch (ActivityNotFoundException | SecurityException e) { }
    }

    // ---- tela

    @Override public void show() {
        if (touch != null) {
            say(touch.state, !link.on ? "Procurando " + link.pc : link.deaf ? link.pc + " não respondeu ao mouse. Atualize o MT Launcher nele." : link.pc, !link.on || link.deaf ? WARN : OK);
            lamp();
            return;
        }
        InputDevice d = core.now();
        say(padName, d == null ? "Nenhum controle" : d.getName(), d == null ? ICE : OK);
        say(padHelp, d == null ? "Ligue o controle neste celular, por Bluetooth ou cabo." : "Aperte os botões: o desenho acompanha.", FOG);
        bluetooth.setVisibility(d == null ? View.VISIBLE : View.GONE);

        boolean known = !link.pc.isEmpty(), type = !link.on && (asking || !known || link.pairing);
        say(pcName, link.pairing ? "Conectando" : link.on ? link.pc : type ? "Conectar a um PC" : "Procurando " + link.pc, link.on ? OK : ICE);
        say(pcHelp, link.on ? link.noDriver ? "Conectado, mas falta o driver do controle virtual no PC. Instale o MT Launcher de novo nele." : Reach.it == null ? "Conectado. Deixe esta tela aberta enquanto joga." : "Conectado. Pode usar outros aplicativos: o controle continua."
            : type ? "No PC, abra o MT Launcher, entre em Ajustes > Controle e escolha Mostrar o código. O celular e o PC precisam estar na mesma rede."
            : "Abra o MT Launcher no PC. O celular e o PC precisam estar na mesma rede.", link.on && link.noDriver ? WARN : FOG);
        hands.setVisibility(link.on ? View.VISIBLE : View.GONE);
        say(note, link.note, WARN);
        note.setVisibility(link.note.isEmpty() ? View.GONE : View.VISIBLE);
        typing.setVisibility(type ? View.VISIBLE : View.GONE);
        connect.setEnabled(!link.pairing);
        connect.setText(link.pairing ? "Conectando" : "Conectar");
        code.setEnabled(!link.pairing);
        change.setText(type ? "Cancelar" : "Usar outro código");
        change.setVisibility(link.pairing || type && !known ? View.GONE : View.VISIBLE);
        if (known) Hub.start(this);
        steady.removeAllViews();
        if (quiet()) missing("A notificação fixa está desligada. É por ela que você vê se o controle está ligado ao PC.", "Permitir a notificação", () -> go(new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, getPackageName())));
        if (limited()) missing("Para poupar bateria, o Android pode fechar o aplicativo no meio do jogo.", "Tirar o limite de bateria", this::battery);
        if (maker()) missing(makerHelp(), samsung() ? "Abrir a lista do Samsung" : "Abrir o início automático", this::makerList);
        if (reaches() && !reached()) missing(REACH, "Usar fora do aplicativo", this::reach);
        else if (reaches() && Build.VERSION.SDK_INT < 34) missing("Neste Android, fora do aplicativo só os botões funcionam. Os analógicos exigem o Android 14.", null, null);
        lamp();
        drawing.invalidate();
    }

    private void missing(String why, String act, Runnable go) {
        TextView t = text(16, FOG, false);
        t.setText(why);
        steady.addView(t, gap(steady.getChildCount() == 0 ? 20 : 24));
        if (act == null) return;
        Button b = button(act, LIFT, ICE);
        b.setOnClickListener(v -> go.run());
        steady.addView(b, gap(10));
    }

    private static void say(TextView t, String s, int color) {
        t.setTextColor(color);
        if (!s.contentEquals(t.getText())) t.setText(s); // repetir o mesmo texto faria o leitor de tela falar de novo
    }

    private void enter() {
        String typed = code.getText().toString().toUpperCase(java.util.Locale.ROOT).replaceAll("[^A-Z0-9]", "");
        if (typed.length() != 8) { code.setError("O código tem 8 letras e números"); return; }
        getSystemService(InputMethodManager.class).hideSoftInputFromWindow(code.getWindowToken(), 0);
        code.setText("");
        asking = false;
        link.pair(typed);
    }

    void touch(boolean open) {
        getSystemService(InputMethodManager.class).hideSoftInputFromWindow(getWindow().getDecorView().getWindowToken(), 0);
        setRequestedOrientation(open ? ActivityInfo.SCREEN_ORIENTATION_PORTRAIT : ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED); // deitado, o teclado cobriria o touchpad
        touch = open ? new Touch(this, link) : null;
        if (!open) { build(); return; }
        touch.setBackgroundColor(ABYSS);
        FrameLayout root = new FrameLayout(this);
        root.setBackgroundColor(ABYSS);
        inset(root);
        root.addView(touch);
        setContentView(root);
        show();
    }

    @Override public void onBackPressed() { if (touch != null) touch(false); else super.onBackPressed(); }

    @Override public void onConfigurationChanged(Configuration c) {
        super.onConfigurationChanged(c);
        if (touch != null) return;
        String typed = code.getText().toString();
        build();
        code.setText(typed);
    }

    private void build() {
        boolean wide = getResources().getConfiguration().orientation == Configuration.ORIENTATION_LANDSCAPE;
        LinearLayout root = new LinearLayout(this), panel = column();
        root.setOrientation(wide ? LinearLayout.HORIZONTAL : LinearLayout.VERTICAL);
        root.setBackgroundColor(ABYSS);
        inset(root);

        SpannableString mark = new SpannableString("MT LAUNCHER");
        mark.setSpan(new ForegroundColorSpan(HOT), 1, 2, 0);
        TextView brand = text(20, ICE, true);
        brand.setText(mark);
        brand.getPaint().setTextSkewX(-.16f);
        brand.setLetterSpacing(.04f);
        panel.addView(brand, gap(0));

        padName = text(24, ICE, true);
        padHelp = text(16, FOG, false);
        bluetooth = button("Abrir o Bluetooth", LIFT, ICE);
        bluetooth.setOnClickListener(v -> { try { startActivity(new Intent(Settings.ACTION_BLUETOOTH_SETTINGS)); } catch (ActivityNotFoundException e) { bluetooth.setVisibility(View.GONE); } });
        panel.addView(padName, gap(20));
        panel.addView(padHelp, gap(2));
        panel.addView(bluetooth, gap(12));

        View rule = new View(this);
        rule.setBackgroundColor(LINE);
        LinearLayout.LayoutParams thin = gap(20);
        thin.height = dp(1);
        thin.width = -1;
        panel.addView(rule, thin);

        pcName = text(24, ICE, true);
        pcName.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        pcHelp = text(16, FOG, false);
        note = text(16, WARN, false);
        note.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        panel.addView(pcName, gap(18));
        panel.addView(pcHelp, gap(2));
        hands = button("Mouse e teclado", LIFT, ICE);
        hands.setOnClickListener(v -> touch(true));
        panel.addView(hands, gap(12));
        panel.addView(note, gap(10));

        typing = column();
        code = new EditText(this);
        code.setHint("Código");
        code.setHintTextColor(FOG);
        code.setTextColor(ICE);
        code.setTextSize(28);
        code.setTypeface(Typeface.create("sans-serif-condensed", Typeface.BOLD));
        code.setLetterSpacing(.12f);
        code.setSingleLine();
        code.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_CAP_CHARACTERS | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        code.setFilters(new InputFilter[] {new InputFilter.AllCaps(), new InputFilter.LengthFilter(9)});
        code.setImeOptions(EditorInfo.IME_ACTION_GO | EditorInfo.IME_FLAG_NO_EXTRACT_UI);
        code.setBackground(new Slab(PANEL, LINE));
        code.setPadding(dp(22), dp(10), dp(22), dp(10));
        code.setOnEditorActionListener((v, a, e) -> { enter(); return true; });
        connect = button("Conectar", HOT, 0xFF14100A);
        connect.setOnClickListener(v -> enter());
        LinearLayout.LayoutParams full = gap(14);
        full.width = -1;
        typing.addView(code, full);
        typing.addView(connect, gap(12));
        panel.addView(typing, new LinearLayout.LayoutParams(-1, -2));

        change = button("Usar outro código", 0, COLD);
        change.setOnClickListener(v -> { asking = !asking; link.leave(asking); show(); });
        panel.addView(change, gap(8));
        steady = column();
        panel.addView(steady, new LinearLayout.LayoutParams(-1, -2));

        ScrollView scroll = new ScrollView(this);
        scroll.setFocusable(false);
        panel.setPadding(dp(24), dp(wide ? 20 : 8), dp(24), dp(24));
        scroll.addView(panel, new ViewGroup.LayoutParams(-1, -2));
        drawing = new PadView(this, core.pad);
        LinearLayout.LayoutParams art = wide ? new LinearLayout.LayoutParams(0, -1, 1) : new LinearLayout.LayoutParams(-1, getResources().getConfiguration().screenHeightDp > 560 ? -2 : dp(150));
        art.setMargins(dp(24), dp(16), dp(wide ? 0 : 24), dp(wide ? 16 : 8));
        root.addView(drawing, art);
        root.addView(scroll, wide ? new LinearLayout.LayoutParams(0, -1, 1) : new LinearLayout.LayoutParams(-1, 0, 1));
        setContentView(root);
        show();
    }

    private static void inset(View root) {
        root.setOnApplyWindowInsetsListener((v, in) -> {
            if (Build.VERSION.SDK_INT >= 30) {
                Insets i = in.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout() | WindowInsets.Type.ime());
                v.setPadding(i.left, i.top, i.right, i.bottom);
            } else v.setPadding(in.getSystemWindowInsetLeft(), in.getSystemWindowInsetTop(), in.getSystemWindowInsetRight(), in.getSystemWindowInsetBottom());
            return in;
        });
    }

    private LinearLayout column() {
        LinearLayout l = new LinearLayout(this);
        l.setOrientation(LinearLayout.VERTICAL);
        return l;
    }

    TextView text(int size, int color, boolean title) {
        TextView t = new TextView(this);
        t.setTextSize(size);
        t.setTextColor(color);
        if (title) t.setTypeface(Typeface.create("sans-serif-condensed", Typeface.BOLD)); else t.setLineSpacing(0, 1.15f);
        return t;
    }

    Button button(String s, int back, int ink) {
        Button b = new Button(this);
        b.setText(s);
        b.setAllCaps(false);
        b.setTextSize(17);
        b.setTextColor(ink);
        b.setTypeface(Typeface.create("sans-serif-medium", Typeface.NORMAL));
        b.setStateListAnimator(null);
        b.setMinHeight(dp(52));
        b.setMinWidth(0);
        b.setPadding(back == 0 ? 0 : dp(26), 0, back == 0 ? dp(12) : dp(26), 0);
        b.setGravity(Gravity.CENTER);
        b.setBackground(back == 0 ? new ColorDrawable(0) : new RippleDrawable(ColorStateList.valueOf(0x40FFFFFF), new Slab(back, 0), new Slab(-1, 0)));
        return b;
    }

    private LinearLayout.LayoutParams gap(int top) {
        LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(-2, -2);
        p.topMargin = dp(top);
        return p;
    }

    int dp(float v) { return Math.round(v * getResources().getDisplayMetrics().density); }

    /** A placa inclinada dos botões do launcher. */
    final class Slab extends Drawable {
        private final Paint fill = new Paint(Paint.ANTI_ALIAS_FLAG), edge = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Path shape = new Path();
        private final boolean lined;

        Slab(int color, int line) {
            fill.setColor(color);
            edge.setColor(line);
            edge.setStyle(Paint.Style.STROKE);
            edge.setStrokeWidth(dp(1));
            lined = line != 0;
        }

        @Override public void draw(Canvas c) {
            android.graphics.Rect r = getBounds();
            float lean = Math.min(r.height() * .158f, dp(9)), in = dp(1);
            shape.rewind();
            shape.moveTo(r.left + lean, r.top + in); shape.lineTo(r.right - in, r.top + in); shape.lineTo(r.right - lean, r.bottom - in); shape.lineTo(r.left + in, r.bottom - in); shape.close();
            c.drawPath(shape, fill);
            if (lined) c.drawPath(shape, edge);
        }

        @Override public void setAlpha(int a) { fill.setAlpha(a); }
        @Override public void setColorFilter(ColorFilter f) { fill.setColorFilter(f); }
        @Override public int getOpacity() { return PixelFormat.TRANSLUCENT; }
    }
}
