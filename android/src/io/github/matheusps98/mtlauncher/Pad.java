package io.github.matheusps98.mtlauncher;

import android.view.InputDevice;
import android.view.KeyEvent;
import android.view.MotionEvent;

/** O controle ligado ao celular, traduzido para o formato que os jogos do PC usam (XInput). */
final class Pad {
    static final int UP = 1, DOWN = 2, LEFT = 4, RIGHT = 8, MENU = 0x10, VIEW = 0x20, LS = 0x40, RS = 0x80, LB = 0x100, RB = 0x200, XBOX = 0x400, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;

    int device = -1;
    private int keys, hat;
    private boolean lt, rt; // gatilho que só tem apertado ou solto
    private float pullL, pullR;
    private final float[] sticks = new float[4];
    private boolean rested; // gatilho em eixo comum só vale depois de mostrar onde fica solto

    int buttons() { return keys | hat; }
    int left() { return lt ? 255 : Math.round(pullL * 255); }
    int right() { return rt ? 255 : Math.round(pullR * 255); }
    float stick(int i) { return sticks[i]; }

    void clear() {
        keys = hat = 0;
        lt = rt = rested = false;
        pullL = pullR = 0;
        java.util.Arrays.fill(sticks, 0);
    }

    static boolean is(InputDevice d) {
        return d != null && !d.isVirtual() && (d.getSources() & InputDevice.SOURCE_JOYSTICK) == InputDevice.SOURCE_JOYSTICK && d.getMotionRange(MotionEvent.AXIS_X) != null;
    }

    /** Falso quando a tecla não é do controle. */
    boolean key(KeyEvent e) {
        boolean down = e.getAction() == KeyEvent.ACTION_DOWN;
        int bit;
        switch (e.getKeyCode()) {
            case KeyEvent.KEYCODE_BUTTON_A: bit = A; break;
            case KeyEvent.KEYCODE_BUTTON_B: bit = B; break;
            case KeyEvent.KEYCODE_BUTTON_X: bit = X; break;
            case KeyEvent.KEYCODE_BUTTON_Y: bit = Y; break;
            case KeyEvent.KEYCODE_BUTTON_L1: bit = LB; break;
            case KeyEvent.KEYCODE_BUTTON_R1: bit = RB; break;
            case KeyEvent.KEYCODE_BUTTON_THUMBL: bit = LS; break;
            case KeyEvent.KEYCODE_BUTTON_THUMBR: bit = RS; break;
            case KeyEvent.KEYCODE_BUTTON_START: case KeyEvent.KEYCODE_MENU: bit = MENU; break;
            case KeyEvent.KEYCODE_BUTTON_SELECT: case KeyEvent.KEYCODE_BACK: bit = VIEW; break;
            case KeyEvent.KEYCODE_BUTTON_MODE: bit = XBOX; break;
            case KeyEvent.KEYCODE_DPAD_UP: bit = UP; break;
            case KeyEvent.KEYCODE_DPAD_DOWN: bit = DOWN; break;
            case KeyEvent.KEYCODE_DPAD_LEFT: bit = LEFT; break;
            case KeyEvent.KEYCODE_DPAD_RIGHT: bit = RIGHT; break;
            case KeyEvent.KEYCODE_BUTTON_L2: lt = down && !analog(e.getDevice(), MotionEvent.AXIS_LTRIGGER, MotionEvent.AXIS_BRAKE); return true;
            case KeyEvent.KEYCODE_BUTTON_R2: rt = down && !analog(e.getDevice(), MotionEvent.AXIS_RTRIGGER, MotionEvent.AXIS_GAS); return true;
            default: return false;
        }
        keys = down ? keys | bit : keys & ~bit;
        return true;
    }

    void motion(MotionEvent e) {
        InputDevice d = e.getDevice();
        boolean pulls = analog(d, MotionEvent.AXIS_LTRIGGER, MotionEvent.AXIS_BRAKE);
        // sem eixo próprio de gatilho e com RX/RY, os gatilhos estão em Z/RZ e o analógico direito em RX/RY
        boolean old = !pulls && d.getMotionRange(MotionEvent.AXIS_RX) != null && d.getMotionRange(MotionEvent.AXIS_RY) != null;
        sticks[0] = e.getAxisValue(MotionEvent.AXIS_X);
        sticks[1] = -e.getAxisValue(MotionEvent.AXIS_Y);
        sticks[2] = e.getAxisValue(old ? MotionEvent.AXIS_RX : MotionEvent.AXIS_Z);
        sticks[3] = -e.getAxisValue(old ? MotionEvent.AXIS_RY : MotionEvent.AXIS_RZ);
        if (pulls) {
            pullL = Math.max(e.getAxisValue(MotionEvent.AXIS_LTRIGGER), e.getAxisValue(MotionEvent.AXIS_BRAKE));
            pullR = Math.max(e.getAxisValue(MotionEvent.AXIS_RTRIGGER), e.getAxisValue(MotionEvent.AXIS_GAS));
        } else if (old) {
            float l = e.getAxisValue(MotionEvent.AXIS_Z), r = e.getAxisValue(MotionEvent.AXIS_RZ);
            rested |= l < 0 && r < 0;
            pullL = rested ? (l + 1) / 2 : 0;
            pullR = rested ? (r + 1) / 2 : 0;
        }
        float x = e.getAxisValue(MotionEvent.AXIS_HAT_X), y = e.getAxisValue(MotionEvent.AXIS_HAT_Y);
        hat = (x < -.5f ? LEFT : x > .5f ? RIGHT : 0) | (y < -.5f ? UP : y > .5f ? DOWN : 0);
    }

    private static boolean analog(InputDevice d, int one, int other) {
        return d != null && (d.getMotionRange(one) != null || d.getMotionRange(other) != null);
    }

    /** Os 12 bytes que o PC espera. */
    byte[] report() {
        java.nio.ByteBuffer b = java.nio.ByteBuffer.allocate(12).putShort((short) buttons()).put((byte) left()).put((byte) right());
        for (float s : sticks) b.putShort((short) Math.round(Math.max(-1, Math.min(1, s)) * 32767));
        return b.array();
    }
}
