package io.github.matheusps98.mtlauncher;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.Context;
import android.content.Intent;
import android.content.pm.ServiceInfo;
import android.os.Build;
import android.os.IBinder;
import android.view.InputDevice;

/** A notificação fixa, que deixa o controle ligado ao PC com o aplicativo fora da tela. */
public final class Hub extends Service {
    static Hub it;
    private Core core;

    static void start(Context c) {
        if (it == null) try { c.startForegroundService(new Intent(c, Hub.class)); } catch (IllegalStateException e) { } // o Android só deixa começar com o aplicativo na tela
    }

    @Override public void onCreate() {
        it = this;
        core = Core.of(this);
        NotificationChannel quiet = new NotificationChannel("ligado", "Controle ligado ao PC", NotificationManager.IMPORTANCE_LOW);
        quiet.setShowBadge(false);
        getSystemService(NotificationManager.class).createNotificationChannel(quiet);
    }

    @Override public int onStartCommand(Intent i, int flags, int id) {
        try {
            if (Build.VERSION.SDK_INT >= 29) startForeground(1, note(), ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE); else startForeground(1, note());
        } catch (RuntimeException e) { stopSelf(); return START_NOT_STICKY; }
        if (i != null && "encerrar".equals(i.getAction())) {
            if (core.face instanceof Main) ((Main) core.face).finishAndRemoveTask();
            stopSelf();
            return START_NOT_STICKY;
        }
        core.keep(true);
        return START_STICKY;
    }

    @Override public void onDestroy() {
        it = null;
        core.keep(false);
    }

    @Override public IBinder onBind(Intent i) { return null; }

    void tell() { getSystemService(NotificationManager.class).notify(1, note()); }

    private Notification note() {
        InputDevice d = core.now();
        PendingIntent open = PendingIntent.getActivity(this, 0, new Intent(this, Main.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK), PendingIntent.FLAG_IMMUTABLE);
        PendingIntent end = PendingIntent.getService(this, 0, new Intent(this, Hub.class).setAction("encerrar"), PendingIntent.FLAG_IMMUTABLE);
        return new Notification.Builder(this, "ligado").setSmallIcon(R.drawable.icon_note).setColor(0xFFFF8A2A).setOngoing(true).setShowWhen(false).setOnlyAlertOnce(true)
            .setVisibility(Notification.VISIBILITY_PUBLIC).setCategory(Notification.CATEGORY_SERVICE)
            .setContentTitle(core.link.on ? "Ligado a " + core.link.pc : "Procurando " + (core.link.pc.isEmpty() ? "o PC" : core.link.pc))
            .setContentText(d == null ? "Nenhum controle neste celular" : d.getName())
            .setContentIntent(open).addAction(new Notification.Action.Builder(null, "Encerrar", end).build()).build();
    }
}
