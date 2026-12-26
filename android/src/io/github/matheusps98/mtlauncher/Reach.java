package io.github.matheusps98.mtlauncher;

import android.accessibilityservice.AccessibilityService;
import android.accessibilityservice.AccessibilityServiceInfo;
import android.content.Intent;
import android.os.Build;
import android.view.InputDevice;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.accessibility.AccessibilityEvent;

/** Fora da tela do aplicativo, o Android só entrega os botões a um serviço de acessibilidade. Este olha o controle, e mais nada. */
public final class Reach extends AccessibilityService {
    static Reach it;
    private Core core;

    @Override protected void onServiceConnected() {
        core = Core.of(this);
        it = this;
        tune();
        if (core.face != null) core.face.show();
    }

    @Override public boolean onUnbind(Intent i) {
        it = null;
        core.release();
        if (core.face != null) core.face.show();
        return false;
    }

    /** Os analógicos só vêm para cá enquanto há um PC: sem ele, o controle continua servindo aos jogos do celular. */
    void tune() {
        if (Build.VERSION.SDK_INT < 34) return;
        AccessibilityServiceInfo info = getServiceInfo();
        int want = core.live() ? InputDevice.SOURCE_JOYSTICK : 0;
        if (info == null || info.getMotionEventSources() == want) return;
        info.setMotionEventSources(want);
        setServiceInfo(info);
    }

    @Override protected boolean onKeyEvent(KeyEvent e) { return core.live() && !core.focused && core.key(e); }
    @Override public void onMotionEvent(MotionEvent e) { core.motion(e); }
    @Override public void onAccessibilityEvent(AccessibilityEvent e) { }
    @Override public void onInterrupt() { }
}
