package io.github.matheusps98.mtlauncher;

import android.content.Context;
import android.text.Editable;
import android.text.InputType;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.View;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputConnection;
import android.view.inputmethod.InputConnectionWrapper;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextView;

/** O mouse e o teclado do PC, na tela do celular. */
final class Touch extends LinearLayout {
    private static final int LEFT = 1, RIGHT = 2, BACKSPACE = 0x08, ENTER = 0x0D;

    private final Main main;
    private final Link link;
    final TextView state;

    Touch(Main main, Link link) {
        super(main);
        this.main = main;
        this.link = link;
        setOrientation(VERTICAL);
        int side = main.dp(16);
        setPadding(side, main.dp(8), side, main.dp(12));

        LinearLayout top = new LinearLayout(main);
        top.setGravity(Gravity.CENTER_VERTICAL);
        Button back = main.button("Voltar", 0, Main.COLD);
        back.setOnClickListener(v -> main.touch(false));
        state = main.text(16, Main.FOG, false);
        state.setGravity(Gravity.END);
        state.setAccessibilityLiveRegion(ACCESSIBILITY_LIVE_REGION_POLITE);
        top.addView(back);
        top.addView(state, new LayoutParams(0, -2, 1));
        addView(top);

        addView(new Slate(main), new LayoutParams(-1, 0, 1));
        addView(row(hold("Esquerdo", LEFT), hold("Direito", RIGHT)));
        addView(new Typed(main), under());
        addView(row(key("Esc", 0x1B), key("Tab", 0x09), key("Windows", 0x5B), key("Enter", ENTER)));
        addView(row(key("\u2190", "Seta para a esquerda", 0x25), key("\u2191", "Seta para cima", 0x26), key("\u2193", "Seta para baixo", 0x28), key("\u2192", "Seta para a direita", 0x27)));
    }

    // ---- o que vai para o PC

    private void press(int button, boolean down) { link.hand(new byte[] {2, (byte) button, (byte) (down ? 1 : 0)}); }
    private void click(int button) { press(button, true); press(button, false); }
    private void tap(int key) { link.hand(new byte[] {5, (byte) key}); }

    // ---- botões

    private LayoutParams under() {
        LayoutParams p = new LayoutParams(-1, -2);
        p.topMargin = main.dp(8);
        return p;
    }

    private View row(View... all) {
        LinearLayout l = new LinearLayout(main);
        for (View v : all) l.addView(v, new LayoutParams(0, main.dp(50), 1));
        l.setLayoutParams(under());
        return l;
    }

    private Button key(String name, int code) { return key(name, name, code); }

    private Button key(String name, String spoken, int code) {
        Button b = main.button(name, Main.LIFT, Main.ICE);
        b.setTextSize(name.length() == 1 ? 21 : 15);
        b.setPadding(0, 0, 0, 0);
        b.setMinWidth(0);
        b.setMinimumWidth(0);
        b.setContentDescription(spoken);
        b.setOnClickListener(v -> tap(code));
        return b;
    }

    /** Botão do mouse: fica apertado enquanto o dedo estiver nele, para arrastar com o outro. */
    private Button hold(String name, int button) {
        Button b = key(name, "Botão " + name.toLowerCase(java.util.Locale.ROOT) + " do mouse", 0);
        b.setOnClickListener(v -> click(button)); // leitor de tela
        b.setOnTouchListener((v, e) -> {
            int a = e.getActionMasked();
            if (a == MotionEvent.ACTION_DOWN) { v.setPressed(true); press(button, true); }
            else if (a == MotionEvent.ACTION_UP || a == MotionEvent.ACTION_CANCEL) { v.setPressed(false); press(button, false); }
            return true;
        });
        return b;
    }

    // ---- touchpad

    private final class Slate extends FrameLayout {
        private static final int QUICK = 250;
        private final float slop = main.dp(6), dot = getResources().getDisplayMetrics().density;
        private float x, y, restX, restY, restW; // o que sobrou do arredondamento
        private int most;
        private long since, before, tapped = -QUICK;
        private boolean moving, dragging;
        private final TextView help;

        Slate(Context c) {
            super(c);
            setBackground(main.new Slab(Main.PANEL, Main.LINE));
            help = main.text(15, Main.FOG, false);
            help.setText("Um dedo move, um toque clica\nDois dedos rolam a página\nToque com dois dedos: botão direito\nToque, segure e mova: arrasta");
            help.setGravity(Gravity.CENTER);
            LayoutParams mid = new LayoutParams(-1, -2, Gravity.CENTER);
            mid.leftMargin = mid.rightMargin = main.dp(16);
            addView(help, mid);
            setContentDescription("Touchpad");
        }

        @Override protected void onSizeChanged(int w, int h, int ow, int oh) {
            super.onSizeChanged(w, h, ow, oh);
            help.setAlpha(h < main.dp(180) ? 0 : 1); // com o teclado aberto não cabe
        }

        @Override public boolean onInterceptTouchEvent(MotionEvent e) { return true; }

        @Override public boolean onTouchEvent(MotionEvent e) {
            int n = e.getPointerCount(), up = e.getActionMasked() == MotionEvent.ACTION_POINTER_UP ? e.getActionIndex() : -1;
            float nx = 0, ny = 0;
            for (int i = 0; i < n; i++) if (i != up) { nx += e.getX(i); ny += e.getY(i); }
            nx /= up < 0 ? n : n - 1;
            ny /= up < 0 ? n : n - 1;
            long now = e.getEventTime();
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_DOWN:
                    requestUnbufferedDispatch(e);
                    most = 1;
                    moving = false;
                    since = before = now;
                    restX = restY = restW = 0;
                    dragging = now - tapped < QUICK;
                    if (dragging) press(LEFT, true); // o segundo toque: solto logo, é clique duplo; segurado, arrasta
                    break;
                case MotionEvent.ACTION_POINTER_DOWN: most = Math.max(most, n); break;
                case MotionEvent.ACTION_MOVE:
                    if (!moving && Math.hypot(nx - x, ny - y) < slop) return true;
                    if (moving) go((nx - x) / dot, (ny - y) / dot, Math.max(1, now - before));
                    moving = true;
                    before = now;
                    break;
                case MotionEvent.ACTION_UP:
                    boolean tap = !moving && now - since < QUICK;
                    if (dragging) press(LEFT, false);
                    else if (tap && most < 3) click(most == 1 ? LEFT : RIGHT);
                    tapped = tap && most == 1 && !dragging ? now : -QUICK;
                    dragging = false;
                    break;
                case MotionEvent.ACTION_CANCEL:
                    if (dragging) press(LEFT, false);
                    dragging = false;
                    break;
            }
            x = nx;
            y = ny;
            return true;
        }

        private void go(float dx, float dy, long ms) {
            if (most > 1 && !dragging) {
                restW += dy * 3; // 40 dp de dedo são um passo da rodinha
                int w = (int) restW;
                restW -= w;
                if (w != 0) link.slide(0, 0, w);
                return;
            }
            float fast = 1.2f + Math.min(2.5f, (float) Math.hypot(dx, dy) / ms * 1.2f); // devagar, precisão; depressa, atravessa a tela
            restX += dx * fast;
            restY += dy * fast;
            int mx = (int) restX, my = (int) restY;
            restX -= mx;
            restY -= my;
            if (mx != 0 || my != 0) link.slide(mx, my, 0);
        }
    }

    // ---- teclado

    /** O que aparece aqui aparece no PC: a cada mudança vai só a diferença. */
    private final class Typed extends EditText implements TextWatcher {
        private String sent = "";

        Typed(Context c) {
            super(c);
            setHint("Digitar no PC");
            setHintTextColor(Main.FOG);
            setTextColor(Main.ICE);
            setTextSize(18);
            setSingleLine();
            setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS); // sem corretor, e o teclado não aprende senhas
            setTypeface(android.graphics.Typeface.DEFAULT);
            setImeOptions(EditorInfo.IME_ACTION_GO | EditorInfo.IME_FLAG_NO_EXTRACT_UI | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING);
            setImportantForAutofill(IMPORTANT_FOR_AUTOFILL_NO);
            setSaveEnabled(false);
            setBackground(main.new Slab(Main.PANEL, Main.LINE));
            setPadding(main.dp(20), main.dp(12), main.dp(20), main.dp(12));
            addTextChangedListener(this);
            setOnEditorActionListener((v, a, e) -> {
                if (e != null && e.getAction() != KeyEvent.ACTION_DOWN) return true;
                tap(ENTER);
                sent = "";
                setText("");
                return true;
            });
        }

        @Override public void beforeTextChanged(CharSequence s, int a, int b, int c) { }
        @Override public void onTextChanged(CharSequence s, int a, int b, int c) { }

        @Override public void afterTextChanged(Editable e) {
            String now = e.toString();
            int same = 0, most = Math.min(now.length(), sent.length());
            while (same < most && now.charAt(same) == sent.charAt(same)) same++;
            if (same > 0 && Character.isHighSurrogate(now.charAt(same - 1))) same--; // não corta um emoji ao meio
            for (int left = sent.codePointCount(same, sent.length()); left > 0; left--) tap(BACKSPACE);
            for (int i = same; i < now.length(); ) {
                int end = Math.min(now.length(), i + 100);
                if (end < now.length() && Character.isHighSurrogate(now.charAt(end - 1))) end++;
                byte[] text = now.substring(i, end).getBytes(java.nio.charset.StandardCharsets.UTF_8);
                link.hand(java.nio.ByteBuffer.allocate(3 + text.length).put((byte) 4).putShort((short) text.length).put(text).array());
                i = end;
            }
            sent = now;
        }

        /** Apagar com o campo vazio também apaga no PC. Cada teclado do Android pede isso de um jeito. */
        @Override public boolean onKeyDown(int key, KeyEvent e) {
            if (key != KeyEvent.KEYCODE_DEL || length() > 0) return super.onKeyDown(key, e);
            tap(BACKSPACE);
            return true;
        }

        @Override public InputConnection onCreateInputConnection(EditorInfo info) {
            InputConnection real = super.onCreateInputConnection(info);
            return real == null ? null : new InputConnectionWrapper(real, true) {
                @Override public boolean deleteSurroundingText(int before, int after) {
                    if (length() == 0 && before > 0) { tap(BACKSPACE); return true; }
                    return super.deleteSurroundingText(before, after);
                }
            };
        }
    }
}
