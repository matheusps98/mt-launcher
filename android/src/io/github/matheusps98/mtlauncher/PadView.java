package io.github.matheusps98.mtlauncher;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.Shader;
import android.graphics.Typeface;
import android.view.View;

/** O mesmo controle desenhado no launcher: acende o que está apertado e, apagado, mostra que não há controle. */
final class PadView extends View {
    private static final int WIDE = 400, TALL = 288, LEFT = 30;
    private final Pad pad;
    private final Paint fill = new Paint(Paint.ANTI_ALIAS_FLAG), line = new Paint(Paint.ANTI_ALIAS_FLAG), text = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Path shell = new Path(), trigger = new Path(), bumper = new Path(), seam = new Path(), cross = new Path();
    private final Shader light = new LinearGradient(0, 58, 0, 271, new int[] {0xFFFBFCFF, 0xFFDFE5EF, 0xFFAAB6CA}, new float[] {0, .55f, 1}, Shader.TileMode.CLAMP);

    PadView(Context c, Pad pad) {
        super(c);
        this.pad = pad;
        setContentDescription("Desenho do controle");
        line.setStyle(Paint.Style.STROKE);
        text.setTypeface(Typeface.create("sans-serif-condensed", Typeface.BOLD));
        text.setTextAlign(Paint.Align.CENTER);
        shell.moveTo(132, 58);
        float[][] curves = {{-29, 0, -47, 13, -57, 41}, {-16, 50, -30, 108, -30, 147}, {0, 38, 29, 47, 49, 25}, {20, -24, 34, -50, 63, -54}, {24, -3, 122, -3, 146, 0}, {29, 4, 43, 30, 63, 54},
            {20, 22, 49, 13, 49, -25}, {0, -39, -14, -97, -30, -147}, {-10, -28, -28, -41, -57, -41}, {-16, 0, -22, 7, -36, 7}};
        for (float[] k : curves) shell.rCubicTo(k[0], k[1], k[2], k[3], k[4], k[5]);
        shell.lineTo(168, 65);
        shell.rCubicTo(-14, 0, -20, -7, -36, -7);
        shell.close();
        trigger.moveTo(101, 46); trigger.rCubicTo(0, -26, 11, -42, 30, -42); trigger.rCubicTo(16, 0, 26, 12, 29, 38); trigger.close();
        bumper.moveTo(80, 86); bumper.rCubicTo(4, -32, 22, -46, 52, -48); bumper.rLineTo(54, 5); bumper.rLineTo(14, 30); bumper.close();
        seam.moveTo(168, 65); seam.rCubicTo(10, 26, 28, 40, 62, 40); seam.moveTo(80, 118); seam.rCubicTo(22, 66, 58, 88, 72, 98);
        cross.addRect(168, 148, 184, 196, Path.Direction.CW); cross.addRect(152, 164, 200, 180, Path.Direction.CW);
    }

    @Override protected void onMeasure(int w, int h) {
        int wide = MeasureSpec.getSize(w), tall = wide * TALL / WIDE;
        setMeasuredDimension(wide, MeasureSpec.getMode(h) == MeasureSpec.UNSPECIFIED ? tall : MeasureSpec.getMode(h) == MeasureSpec.EXACTLY ? MeasureSpec.getSize(h) : Math.min(tall, MeasureSpec.getSize(h)));
    }

    @Override protected void onDraw(Canvas c) {
        float scale = Math.min(getWidth() / (float) WIDE, getHeight() / (float) TALL);
        c.translate((getWidth() - WIDE * scale) / 2, (getHeight() - TALL * scale) / 2);
        c.scale(scale, scale);
        c.translate(-LEFT, 0);
        if (pad.device < 0) c.saveLayerAlpha(LEFT, 0, LEFT + WIDE, TALL, 70); // sem controle, só a silhueta
        int b = pad.buttons();

        side(c, pad.left(), b & Pad.LB);
        c.save();
        c.scale(-1, 1, 230, 0);
        side(c, pad.right(), b & Pad.RB);
        c.restore();

        fill.setShader(light);
        c.drawPath(shell, fill);
        fill.setShader(null);
        line.setColor(0x8C93A1BA);
        line.setStrokeWidth(1);
        c.drawPath(seam, line);
        c.save();
        c.scale(-1, 1, 230, 0);
        c.drawPath(seam, line);
        c.restore();
        word(c, "LT", 131, 29, 11, 0xFF5A6780); word(c, "RT", 329, 29, 11, 0xFF5A6780);
        word(c, "LB", 138, 54, 11, 0xFF5A6780); word(c, "RB", 322, 54, 11, 0xFF5A6780);

        stick(c, 130, 118, 0, b & Pad.LS);
        stick(c, 284, 172, 2, b & Pad.RS);
        disc(c, 176, 172, 30, 0xFFB9C4D6);
        fill.setColor(0xFF161C29);
        c.drawPath(cross, fill);
        fill.setColor(0xFF4DB8FF);
        if ((b & Pad.UP) != 0) c.drawRect(168, 148, 184, 164, fill);
        if ((b & Pad.DOWN) != 0) c.drawRect(168, 180, 184, 196, fill);
        if ((b & Pad.LEFT) != 0) c.drawRect(152, 164, 168, 180, fill);
        if ((b & Pad.RIGHT) != 0) c.drawRect(184, 164, 200, 180, fill);

        face(c, "Y", 330, 87, 0xFFFFC83D, b & Pad.Y);
        face(c, "B", 361, 118, 0xFFFF5F57, b & Pad.B);
        face(c, "A", 330, 149, 0xFF7ED35A, b & Pad.A);
        face(c, "X", 299, 118, 0xFF4C9DFF, b & Pad.X);

        boolean xbox = (b & Pad.XBOX) != 0;
        disc(c, 230, 84, 17, xbox ? 0xFFFFFFFF : 0xFF10141D);
        line.setColor(xbox ? 0xFF10141D : 0xFFFFFFFF);
        line.setStrokeWidth(4);
        c.drawLine(222, 77, 237, 93, line);
        c.drawLine(238, 77, 223, 93, line);
        boolean view = (b & Pad.VIEW) != 0, menu = (b & Pad.MENU) != 0;
        disc(c, 203, 122, 9, view ? 0xFF4DB8FF : 0xFF10141D);
        disc(c, 257, 122, 9, menu ? 0xFF4DB8FF : 0xFF10141D);
        line.setStrokeWidth(1.3f);
        line.setColor(view ? 0xFF060A13 : 0xFFEAF1FF);
        c.drawRect(199, 118.5f, 204, 123, line);
        c.drawRect(202, 121, 207, 125.5f, line);
        line.setColor(menu ? 0xFF060A13 : 0xFFEAF1FF);
        for (int y = 119; y <= 125; y += 3) c.drawLine(253, y, 261, y, line);
    }

    private void side(Canvas c, int pull, int shoulder) {
        fill.setColor(0xFFDDE4EF);
        c.drawPath(trigger, fill);
        fill.setColor(0xFFFF8A2A);
        fill.setAlpha(pull);
        c.drawPath(trigger, fill);
        fill.setColor(shoulder != 0 ? 0xFF4DB8FF : 0xFFEEF2F8); // cor nova traz a opacidade cheia de volta
        c.drawPath(bumper, fill);
    }

    private void stick(Canvas c, float x, float y, int axis, int pressed) {
        disc(c, x, y, 30, 0xFFB9C4D6);
        x += pad.stick(axis) * 9;
        y -= pad.stick(axis + 1) * 9;
        disc(c, x, y, 23, 0xFF161C29);
        disc(c, x, y, 15.5f, pressed != 0 ? 0xFF4DB8FF : 0xFF2B364B);
    }

    private void face(Canvas c, String s, float x, float y, int color, int pressed) {
        disc(c, x, y, 14.5f, pressed != 0 ? color : 0xFF10141D);
        word(c, s, x, y + 6.5f, 18, pressed != 0 ? 0xFF060A13 : color);
    }

    private void disc(Canvas c, float x, float y, float r, int color) {
        fill.setColor(color);
        c.drawCircle(x, y, r, fill);
    }

    private void word(Canvas c, String s, float x, float y, float size, int color) {
        text.setColor(color);
        text.setTextSize(size);
        c.drawText(s, x, y, text);
    }
}
