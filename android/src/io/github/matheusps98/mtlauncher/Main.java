package io.github.matheusps98.mtlauncher;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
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
import android.hardware.input.InputManager;
import android.net.wifi.WifiManager;
import android.os.Build;
import android.os.Bundle;
import android.os.VibrationEffect;
import android.os.Vibrator;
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
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

/** Uma tela só: o controle ligado ao celular, o PC que o recebe e o código que apresenta os dois. */
public final class Main extends Activity implements Link.Events, InputManager.InputDeviceListener {
    private static final int ABYSS = 0xFF060A13, PANEL = 0xFF121E35, LIFT = 0xFF1B2B49, LINE = 0xFF2C4069, ICE = 0xFFEAF1FF, FOG = 0xFF9DB0D0, COLD = 0xFF4DB8FF, HOT = 0xFFFF8A2A, OK = 0xFF5FD6A0, WARN = 0xFFFFC44D;

    private final Pad pad = new Pad();
    private Link link;
    private InputManager inputs;
    private WifiManager.MulticastLock hear;
    private WifiManager.WifiLock awake;
    private PadView drawing;
    private TextView padName, padHelp, pcName, pcHelp, note;
    private Button bluetooth, connect, change;
    private EditText code;
    private LinearLayout typing;
    private boolean asking, shaking;

    @Override protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON); // com a tela apagada, o Android não entrega os botões
        getWindow().setBackgroundDrawable(new ColorDrawable(ABYSS));
        getWindow().setStatusBarColor(ABYSS);
        getWindow().setNavigationBarColor(ABYSS);
        String name = Settings.Global.getString(getContentResolver(), "device_name");
        if (name == null || name.trim().isEmpty()) name = Build.MODEL;
        link = new Link(getSharedPreferences("mt", MODE_PRIVATE), name.length() > 40 ? name.substring(0, 40) : name, this);
        inputs = getSystemService(InputManager.class);
        WifiManager wifi = getApplicationContext().getSystemService(WifiManager.class);
        hear = wifi.createMulticastLock("MT Launcher");
        awake = wifi.createWifiLock(Build.VERSION.SDK_INT >= 29 ? WifiManager.WIFI_MODE_FULL_LOW_LATENCY : WifiManager.WIFI_MODE_FULL_HIGH_PERF, "MT Launcher");
        build();
        if (Build.VERSION.SDK_INT >= 30) getWindow().getDecorView().requestUnbufferedDispatch(InputDevice.SOURCE_CLASS_JOYSTICK); // sem esperar o próximo quadro da tela
    }

    @Override protected void onStart() {
        super.onStart();
        inputs.registerInputDeviceListener(this, null);
        find();
        hear.acquire();
        awake.acquire();
        link.start();
    }

    @Override protected void onStop() {
        super.onStop();
        inputs.unregisterInputDeviceListener(this);
        pad.clear();
        link.set(pad.report());
        link.stop();
        shake(0, 0);
        hear.release();
        awake.release();
    }

    @Override public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);
        if (!focused) { pad.clear(); push(); } // o "soltei" iria para a outra janela
    }

    // ---- controle

    private void find() {
        pad.device = -1;
        pad.clear();
        for (int id : InputDevice.getDeviceIds()) if (Pad.is(InputDevice.getDevice(id))) { pad.device = id; break; }
        push();
        show();
    }

    private InputDevice now() { return pad.device < 0 ? null : InputDevice.getDevice(pad.device); } // -1, no Android, é um teclado interno

    @Override public void onInputDeviceAdded(int id) { if (pad.device < 0) find(); }
    @Override public void onInputDeviceChanged(int id) { if (pad.device < 0 || id == pad.device) find(); }
    @Override public void onInputDeviceRemoved(int id) { if (id == pad.device) find(); }

    /** O evento é de um controle? Se for de outro, passa a valer o que está sendo usado. */
    private boolean ours(InputDevice d) {
        if (!Pad.is(d)) {
            InputDevice now = now(); // alguns controles mandam parte dos botões por um segundo dispositivo
            return d != null && now != null && d.getVendorId() != 0 && d.getVendorId() == now.getVendorId() && d.getProductId() == now.getProductId();
        }
        if (d.getId() != pad.device) {
            pad.clear();
            pad.device = d.getId();
            show();
        }
        return true;
    }

    @Override public boolean dispatchKeyEvent(KeyEvent e) {
        if (!ours(e.getDevice()) || !pad.key(e)) return super.dispatchKeyEvent(e);
        push();
        return true;
    }

    @Override public boolean dispatchGenericMotionEvent(MotionEvent e) {
        if (!e.isFromSource(InputDevice.SOURCE_JOYSTICK) || e.getAction() != MotionEvent.ACTION_MOVE || !ours(e.getDevice())) return super.dispatchGenericMotionEvent(e);
        pad.motion(e);
        push();
        return true;
    }

    private void push() {
        link.set(pad.report());
        drawing.invalidate();
    }

    // ---- o que vem do PC, em outra linha de execução

    @Override public void changed() { runOnUiThread(this::show); }

    /** O PC repete a cada meio segundo enquanto o jogo quiser vibração; se ele sumir, ela acaba sozinha. */
    @Override public void shake(int big, int small) {
        runOnUiThread(() -> {
            int force = Math.max(big, small);
            InputDevice d = now();
            if (d == null || force == 0 && !shaking) return;
            Vibrator motor = d.getVibrator();
            shaking = force > 0;
            if (shaking) motor.vibrate(VibrationEffect.createOneShot(1000, force)); else motor.cancel();
        });
    }

    // ---- tela

    private void show() {
        InputDevice d = now();
        say(padName, d == null ? "Nenhum controle" : d.getName(), d == null ? ICE : OK);
        say(padHelp, d == null ? "Ligue o controle neste celular, por Bluetooth ou cabo." : "Aperte os botões: o desenho acompanha.", FOG);
        bluetooth.setVisibility(d == null ? View.VISIBLE : View.GONE);

        boolean known = !link.pc.isEmpty(), type = !link.on && (asking || !known || link.pairing);
        say(pcName, link.pairing ? "Conectando" : link.on ? link.pc : type ? "Conectar a um PC" : "Procurando " + link.pc, link.on ? OK : ICE);
        say(pcHelp, link.on ? link.noDriver ? "Conectado, mas falta o driver do controle virtual no PC. Instale o MT Launcher de novo nele." : "Conectado. Deixe esta tela aberta enquanto joga."
            : type ? "No PC, abra o MT Launcher, entre em Ajustes > Controle e escolha Mostrar o código. O celular e o PC precisam estar na mesma rede."
            : "Abra o MT Launcher no PC. O celular e o PC precisam estar na mesma rede.", link.on && link.noDriver ? WARN : FOG);
        say(note, link.note, WARN);
        note.setVisibility(link.note.isEmpty() ? View.GONE : View.VISIBLE);
        typing.setVisibility(type ? View.VISIBLE : View.GONE);
        connect.setEnabled(!link.pairing);
        connect.setText(link.pairing ? "Conectando" : "Conectar");
        code.setEnabled(!link.pairing);
        change.setText(type ? "Cancelar" : "Usar outro código");
        change.setVisibility(link.pairing || type && !known ? View.GONE : View.VISIBLE);
        drawing.invalidate();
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

    @Override public void onConfigurationChanged(Configuration c) {
        super.onConfigurationChanged(c);
        String typed = code.getText().toString();
        build();
        code.setText(typed);
    }

    private void build() {
        boolean wide = getResources().getConfiguration().orientation == Configuration.ORIENTATION_LANDSCAPE;
        LinearLayout root = new LinearLayout(this), panel = column();
        root.setOrientation(wide ? LinearLayout.HORIZONTAL : LinearLayout.VERTICAL);
        root.setBackgroundColor(ABYSS);
        root.setOnApplyWindowInsetsListener((v, in) -> {
            if (Build.VERSION.SDK_INT >= 30) {
                Insets i = in.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout() | WindowInsets.Type.ime());
                v.setPadding(i.left, i.top, i.right, i.bottom);
            } else v.setPadding(in.getSystemWindowInsetLeft(), in.getSystemWindowInsetTop(), in.getSystemWindowInsetRight(), in.getSystemWindowInsetBottom());
            return in;
        });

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
        bluetooth.setOnClickListener(v -> { try { startActivity(new Intent(Settings.ACTION_BLUETOOTH_SETTINGS)); } catch (android.content.ActivityNotFoundException e) { bluetooth.setVisibility(View.GONE); } });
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

        ScrollView scroll = new ScrollView(this);
        scroll.setFocusable(false);
        panel.setPadding(dp(24), dp(wide ? 20 : 8), dp(24), dp(24));
        scroll.addView(panel, new ViewGroup.LayoutParams(-1, -2));
        drawing = new PadView(this, pad);
        LinearLayout.LayoutParams art = wide ? new LinearLayout.LayoutParams(0, -1, 1) : new LinearLayout.LayoutParams(-1, getResources().getConfiguration().screenHeightDp > 560 ? -2 : dp(150));
        art.setMargins(dp(24), dp(16), dp(wide ? 0 : 24), dp(wide ? 16 : 8));
        root.addView(drawing, art);
        root.addView(scroll, wide ? new LinearLayout.LayoutParams(0, -1, 1) : new LinearLayout.LayoutParams(-1, 0, 1));
        setContentView(root);
        show();
    }

    private LinearLayout column() {
        LinearLayout l = new LinearLayout(this);
        l.setOrientation(LinearLayout.VERTICAL);
        return l;
    }

    private TextView text(int size, int color, boolean title) {
        TextView t = new TextView(this);
        t.setTextSize(size);
        t.setTextColor(color);
        if (title) t.setTypeface(Typeface.create("sans-serif-condensed", Typeface.BOLD)); else t.setLineSpacing(0, 1.15f);
        return t;
    }

    private Button button(String s, int back, int ink) {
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

    private int dp(float v) { return Math.round(v * getResources().getDisplayMetrics().density); }

    /** A placa inclinada dos botões do launcher. */
    private final class Slab extends Drawable {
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
            float lean = r.height() * .158f, in = dp(1);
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
