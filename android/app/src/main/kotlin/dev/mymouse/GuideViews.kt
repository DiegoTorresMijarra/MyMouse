package dev.mymouse

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.os.SystemClock
import android.view.View
import dev.mymouse.core.guide.Challenge
import dev.mymouse.core.guide.DesktopRect
import dev.mymouse.core.guide.PracticeDesktop
import dev.mymouse.core.guide.StepColor
import dev.mymouse.core.guide.StepProgress
import dev.mymouse.core.guide.StepState
import dev.mymouse.core.guide.StepTarget
import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.min
import kotlin.math.sin

/** Las ilustraciones de la guía (docs/spec-v7-guia.md §2): dibujadas con `Canvas` y el tema elegido, sin imágenes. */
enum class Art { PHONE_PC, GESTURES, SHAPES_WIDGETS, WINDOWS_BLUETOOTH, DEV_OPTIONS, USB_DEBUGGING, USB_CABLE, SMARTSCREEN }

/** Una ilustración en un lienzo de 300 × 170 unidades que se escala para caber. */
@SuppressLint("ViewConstructor")
class ArtView(context: Context, private val art: Art) : View(context) {
    private val d = resources.displayMetrics.density
    private val line = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        color = GlassTheme.TEXT_SECONDARY
        strokeWidth = 2f
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }
    private val soft = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = GlassTheme.ELEVATED }
    private val fill = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = GlassTheme.TEXT_SECONDARY }
    private val mark = Paint(Paint.ANTI_ALIAS_FLAG)
    private val markLine = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = 3f
        strokeCap = Paint.Cap.ROUND
    }
    private val label = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        textAlign = Paint.Align.CENTER
        isFakeBoldText = true
        textSize = 14f
    }
    private val path = Path()

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        setMeasuredDimension(MeasureSpec.getSize(widthMeasureSpec), (HEIGHT_DP * d).toInt())
    }

    override fun onDraw(canvas: Canvas) {
        val s = min(width / W, height / H)
        mark.color = GlassTheme.accent
        markLine.color = GlassTheme.accent
        label.color = GlassTheme.accent
        canvas.save()
        canvas.translate((width - W * s) / 2, (height - H * s) / 2)
        canvas.scale(s, s)
        when (art) {
            Art.PHONE_PC -> phoneAndPc(canvas)
            Art.GESTURES -> gestures(canvas)
            Art.SHAPES_WIDGETS -> shapesAndWidgets(canvas)
            Art.WINDOWS_BLUETOOTH -> windowsBluetooth(canvas)
            Art.DEV_OPTIONS -> devOptions(canvas)
            Art.USB_DEBUGGING -> usbDebugging(canvas)
            Art.USB_CABLE -> usbCable(canvas)
            Art.SMARTSCREEN -> smartScreen(canvas)
        }
        canvas.restore()
    }

    // ---- Piezas ----

    private fun box(c: Canvas, l: Float, t: Float, r: Float, b: Float, radius: Float = 8f, p: Paint = line) = c.drawRoundRect(l, t, r, b, radius, radius, p)

    private fun phone(c: Canvas, cx: Float, top: Float, w: Float, h: Float) {
        box(c, cx - w / 2, top, cx + w / 2, top + h, 10f, soft)
        box(c, cx - w / 2, top, cx + w / 2, top + h, 10f)
        c.drawLine(cx - w / 6, top + 7, cx + w / 6, top + 7, line)
    }

    private fun monitor(c: Canvas, l: Float, t: Float, r: Float, b: Float) {
        box(c, l, t, r, b, 6f, soft)
        box(c, l, t, r, b, 6f)
        val mid = (l + r) / 2
        c.drawLine(mid, b, mid, b + 10, line)
        c.drawLine(mid - 18, b + 10, mid + 18, b + 10, line)
    }

    private fun dot(c: Canvas, x: Float, y: Float, r: Float = 5f) = c.drawCircle(x, y, r, mark)

    private fun arrow(c: Canvas, x0: Float, y0: Float, x1: Float, y1: Float, p: Paint = markLine) {
        c.drawLine(x0, y0, x1, y1, p)
        val a = Math.atan2((y1 - y0).toDouble(), (x1 - x0).toDouble())
        for (sign in listOf(-1, 1)) {
            val b = a + PI + sign * PI / 6
            c.drawLine(x1, y1, x1 + 8 * cos(b).toFloat(), y1 + 8 * sin(b).toFloat(), p)
        }
    }

    private fun toggle(c: Canvas, cx: Float, cy: Float, on: Boolean) {
        box(c, cx - 14, cy - 7, cx + 14, cy + 7, 7f, if (on) mark else soft)
        c.drawCircle(if (on) cx + 7 else cx - 7, cy, 5f, fill.apply { color = if (on) GlassTheme.TEXT else GlassTheme.TEXT_TERTIARY })
        fill.color = GlassTheme.TEXT_SECONDARY
    }

    private fun lines(c: Canvas, l: Float, t: Float, r: Float, rows: Int, gap: Float = 12f) {
        for (i in 0 until rows) c.drawLine(l, t + i * gap, if (i % 3 == 2) l + (r - l) * 0.6f else r, t + i * gap, line)
    }

    private fun number(c: Canvas, x: Float, y: Float, n: Int) {
        c.drawCircle(x, y, 9f, mark)
        label.color = GlassTheme.TEXT
        c.drawText(n.toString(), x, y + 5f, label)
        label.color = GlassTheme.accent
    }

    // ---- Las ilustraciones ----

    private fun phoneAndPc(c: Canvas) {
        monitor(c, 150f, 25f, 280f, 105f)
        phone(c, 70f, 45f, 52f, 100f)
        for (i in 0..3) c.drawCircle(100f + i * 12f, 100f - i * 8f, 2.5f, mark)
        arrow(c, 136f, 68f, 150f, 62f)
        // El cursor en el monitor.
        path.reset()
        path.moveTo(205f, 48f); path.lineTo(205f, 72f); path.lineTo(212f, 66f); path.lineTo(218f, 78f); path.lineTo(223f, 75f); path.lineTo(217f, 63f); path.lineTo(226f, 63f); path.close()
        c.drawPath(path, mark)
        dot(c, 70f, 112f, 6f)
    }

    private fun gestures(c: Canvas) {
        box(c, 25f, 15f, 275f, 155f, 14f, soft)
        box(c, 25f, 15f, 275f, 155f, 14f)
        // Dos dedos y scroll.
        dot(c, 60f, 65f); dot(c, 80f, 65f); arrow(c, 105f, 80f, 105f, 45f); arrow(c, 105f, 50f, 105f, 85f)
        // Pellizco.
        dot(c, 190f, 70f); dot(c, 212f, 48f); arrow(c, 182f, 78f, 168f, 90f); arrow(c, 220f, 40f, 234f, 28f)
        // Tres dedos hacia arriba.
        dot(c, 50f, 125f); dot(c, 68f, 125f); dot(c, 86f, 125f); arrow(c, 110f, 135f, 110f, 108f)
        // Cuatro dedos.
        for (i in 0..3) { dot(c, 175f + i * 20f, 125f, 4.5f); c.drawCircle(175f + i * 20f, 125f, 10f, line) }
    }

    private fun shapesAndWidgets(c: Canvas) {
        box(c, 20f, 15f, 195f, 155f, 14f, soft)
        box(c, 20f, 15f, 195f, 155f, 14f)
        // Una forma dibujada (círculo casi cerrado).
        path.reset()
        path.addArc(RectF(75f, 45f, 145f, 115f), -70f, 320f)
        c.drawPath(path, markLine)
        dot(c, 40f, 135f, 4f); dot(c, 55f, 135f, 4f); dot(c, 70f, 135f, 4f); dot(c, 85f, 135f, 4f)
        // El panel de widgets.
        box(c, 210f, 15f, 280f, 155f, 14f, soft)
        box(c, 210f, 15f, 280f, 155f, 14f)
        for (i in 0..2) {
            c.drawCircle(245f, 45f + i * 40f, 14f, if (i == 1) mark else line)
        }
    }

    private fun windowsBluetooth(c: Canvas) {
        box(c, 20f, 10f, 280f, 160f, 8f, soft)
        box(c, 20f, 10f, 280f, 160f, 8f)
        c.drawLine(20f, 30f, 280f, 30f, line)
        for (i in 0..2) c.drawCircle(262f - i * 12f, 20f, 2.5f, fill)
        lines(c, 32f, 48f, 78f, 6, 16f)
        // «+ Agregar dispositivo»
        box(c, 100f, 44f, 262f, 70f, 6f, mark.apply { alpha = 60 })
        mark.alpha = 255
        box(c, 100f, 44f, 262f, 70f, 6f, markLine)
        c.drawLine(114f, 57f, 128f, 57f, markLine); c.drawLine(121f, 50f, 121f, 64f, markLine)
        c.drawLine(138f, 57f, 220f, 57f, line)
        // El móvil en la lista.
        box(c, 100f, 84f, 262f, 114f, 6f)
        phone(c, 120f, 88f, 14f, 22f)
        c.drawLine(142f, 99f, 220f, 99f, line)
        number(c, 92f, 57f, 1)
        number(c, 92f, 99f, 2)
        lines(c, 100f, 130f, 262f, 2, 12f)
    }

    private fun devOptions(c: Canvas) {
        phone(c, 150f, 5f, 100f, 160f)
        lines(c, 116f, 36f, 184f, 3, 12f)
        box(c, 112f, 76f, 188f, 100f, 6f, markLine)
        c.drawLine(120f, 88f, 160f, 88f, line)
        label.textSize = 15f
        c.drawText("7×", 175f, 93f, label)
        lines(c, 116f, 118f, 184f, 3, 12f)
        // El dedo que toca.
        c.drawCircle(150f, 88f, 22f, markLine)
        dot(c, 150f, 88f, 6f)
        c.drawCircle(150f, 88f, 32f, line)
    }

    private fun usbDebugging(c: Canvas) {
        phone(c, 150f, 5f, 100f, 160f)
        lines(c, 116f, 36f, 184f, 3, 12f)
        box(c, 112f, 74f, 188f, 102f, 6f, markLine)
        c.drawLine(120f, 88f, 148f, 88f, line)
        toggle(c, 170f, 88f, true)
        lines(c, 116f, 118f, 184f, 3, 12f)
    }

    private fun usbCable(c: Canvas) {
        phone(c, 55f, 30f, 50f, 100f)
        monitor(c, 190f, 30f, 280f, 100f)
        // El cable.
        path.reset()
        path.moveTo(80f, 118f)
        path.cubicTo(110f, 160f, 150f, 160f, 190f, 118f)
        c.drawPath(path, markLine)
        box(c, 72f, 112f, 88f, 124f, 3f, mark)
        box(c, 182f, 112f, 198f, 124f, 3f, mark)
        val green = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = GlassTheme.GREEN }
        c.drawCircle(270f, 40f, 5f, green)
        label.textSize = 12f
        c.drawText("USB", 135f, 150f, label)
    }

    private fun smartScreen(c: Canvas) {
        box(c, 40f, 8f, 260f, 162f, 6f, soft)
        box(c, 40f, 8f, 260f, 162f, 6f)
        c.drawRect(41f, 9f, 259f, 34f, mark.apply { alpha = 200 })
        mark.alpha = 255
        c.drawLine(54f, 21f, 150f, 21f, Paint(Paint.ANTI_ALIAS_FLAG).apply { color = GlassTheme.TEXT; strokeWidth = 3f; strokeCap = Paint.Cap.ROUND })
        lines(c, 54f, 54f, 246f, 3, 12f)
        // «Más información» (1) y «Ejecutar de todas formas» (2).
        c.drawLine(54f, 96f, 126f, 96f, markLine)
        number(c, 140f, 96f, 1)
        box(c, 150f, 126f, 246f, 150f, 5f, markLine)
        c.drawLine(160f, 138f, 236f, 138f, line)
        number(c, 138f, 138f, 2)
    }

    private companion object {
        const val W = 300f
        const val H = 170f
        const val HEIGHT_DP = 170
    }
}

/** La animación de "cómo se hace" de un reto: dedos dibujados sobre un trackpad en miniatura (docs/spec-v7-guia.md §2.6). */
@SuppressLint("ViewConstructor")
class HowToView(context: Context) : View(context) {
    private val d = resources.displayMetrics.density
    var challenge: Challenge = Challenge.MOVE
        set(value) {
            field = value
            invalidate()
        }

    private val padPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = GlassTheme.ELEVATED }
    private val edge = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        color = GlassTheme.BORDER
        strokeWidth = d
    }
    private val finger = Paint(Paint.ANTI_ALIAS_FLAG)
    private val ring = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = 2 * d
    }
    private val trail = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = 3 * d
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }
    private val path = Path()

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        setMeasuredDimension(MeasureSpec.getSize(widthMeasureSpec), (84 * d).toInt())
    }

    private fun seg(t: Float, from: Float, to: Float) = ((t - from) / (to - from)).coerceIn(0f, 1f)
    private fun lerp(a: Float, b: Float, u: Float) = a + (b - a) * u

    override fun onDraw(canvas: Canvas) {
        finger.color = GlassTheme.accent
        ring.color = GlassTheme.accent
        trail.color = GlassTheme.accent
        trail.alpha = 120
        val pad = RectF(0f, 0f, width.toFloat(), height.toFloat())
        canvas.drawRoundRect(pad, 10 * d, 10 * d, padPaint)
        canvas.drawRoundRect(pad, 10 * d, 10 * d, edge)
        val t = (SystemClock.uptimeMillis() % PERIOD_MS) / PERIOD_MS.toFloat()
        fun x(f: Float) = width * (0.15f + 0.7f * f)
        fun y(f: Float) = height * (0.15f + 0.7f * f)
        fun finger(fx: Float, fy: Float) = canvas.drawCircle(x(fx), y(fy), 7 * d, finger)
        fun tap(fx: Float, fy: Float, from: Float, to: Float) {
            if (t < from || t > to) return
            val u = seg(t, from, to)
            finger(fx, fy)
            ring.alpha = (255 * (1 - u)).toInt()
            canvas.drawCircle(x(fx), y(fy), (9 + 14 * u) * d, ring)
        }
        fun line(fx0: Float, fy0: Float, fx1: Float, fy1: Float) = canvas.drawLine(x(fx0), y(fy0), x(fx1), y(fy1), trail)
        when (challenge) {
            Challenge.MOVE -> {
                val u = seg(t, 0.1f, 0.85f)
                line(0.1f, 0.8f, lerp(0.1f, 0.9f, u), lerp(0.8f, 0.2f, u))
                finger(lerp(0.1f, 0.9f, u), lerp(0.8f, 0.2f, u))
            }

            Challenge.CLICK -> tap(0.5f, 0.5f, 0.15f, 0.6f)
            Challenge.RIGHT_CLICK -> {
                tap(0.42f, 0.5f, 0.15f, 0.6f)
                tap(0.58f, 0.5f, 0.15f, 0.6f)
            }

            Challenge.SCROLL -> {
                val fy = lerp(0.85f, 0.15f, seg(t, 0.1f, 0.85f))
                line(0.44f, 0.85f, 0.44f, fy)
                line(0.56f, 0.85f, 0.56f, fy)
                finger(0.44f, fy)
                finger(0.56f, fy)
            }

            Challenge.DRAG -> {
                tap(0.2f, 0.5f, 0.05f, 0.25f)
                if (t in 0.3f..0.9f) {
                    val fx = lerp(0.2f, 0.85f, seg(t, 0.4f, 0.85f))
                    line(0.2f, 0.5f, fx, 0.5f)
                    finger(fx, 0.5f)
                    ring.alpha = 255
                    canvas.drawCircle(x(fx), y(0.5f), 14 * d, ring)
                }
            }

            Challenge.ZOOM -> {
                val g = lerp(0.06f, 0.3f, seg(t, 0.1f, 0.85f))
                line(0.5f - 0.06f, 0.5f + 0.06f, 0.5f - g, 0.5f + g)
                line(0.5f + 0.06f, 0.5f - 0.06f, 0.5f + g, 0.5f - g)
                finger(0.5f - g, 0.5f + g)
                finger(0.5f + g, 0.5f - g)
            }

            Challenge.THREE_FINGERS -> {
                // Arriba, abajo y de lado, una detrás de otra.
                val phase = (t * 3).toInt().coerceAtMost(2)
                val u = seg((t * 3) - phase, 0.1f, 0.9f)
                for (k in 0..2) {
                    val bx = 0.35f + 0.15f * k
                    when (phase) {
                        0 -> finger(bx, lerp(0.8f, 0.2f, u))
                        1 -> finger(bx, lerp(0.2f, 0.8f, u))
                        else -> finger(lerp(bx - 0.2f, bx + 0.2f, u), 0.5f)
                    }
                }
            }

            Challenge.FOUR_FINGERS -> {
                for (k in 0..3) {
                    tap(0.2f + 0.2f * k, 0.5f, 0.1f, 0.4f)
                    tap(0.2f + 0.2f * k, 0.5f, 0.5f, 0.8f)
                }
            }

            Challenge.SHAPE -> {
                if (t < 0.35f) {
                    for (k in 0..3) {
                        finger(0.2f + 0.2f * k, 0.5f)
                        ring.alpha = 255
                        canvas.drawCircle(x(0.2f + 0.2f * k), y(0.5f), (9 + 5 * seg(t, 0f, 0.35f)) * d, ring)
                    }
                } else {
                    val u = seg(t, 0.4f, 0.95f)
                    path.reset()
                    val n = (40 * u).toInt().coerceAtLeast(1)
                    for (i in 0..n) {
                        val a = -PI / 2 + 2 * PI * i / 40
                        val px = x(0.5f + 0.2f * cos(a).toFloat())
                        val py = y(0.5f + 0.3f * sin(a).toFloat())
                        if (i == 0) path.moveTo(px, py) else path.lineTo(px, py)
                    }
                    canvas.drawPath(path, trail)
                    val a = -PI / 2 + 2 * PI * n / 40
                    finger(0.5f + 0.2f * cos(a).toFloat(), 0.5f + 0.3f * sin(a).toFloat())
                }
            }
        }
        postInvalidateOnAnimation()
    }

    private companion object {
        const val PERIOD_MS = 2_600L
    }
}

/**
 * El monitor de la zona de práctica: dibuja el estado de un [PracticeDesktop] (cursor, ventanas, icono, carpeta, menú y teclado).
 * Todo en coordenadas del escritorio (1920 × 1080) y escalado al tamaño de la vista; el reto actual se resalta con el acento.
 */
@SuppressLint("ViewConstructor")
class DesktopView(context: Context, var desktop: PracticeDesktop) : View(context) {
    private val d = resources.displayMetrics.density

    /** Los pasos del reto que se está intentando: el elemento de cada uno se rodea con el color del paso y su número (v7.3). */
    var steps: List<StepProgress> = emptyList()
        set(value) {
            field = value
            invalidate()
        }

    private val halo = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = 16f
        color = StepPalette.HALO
    }
    private val badgeFill = Paint(Paint.ANTI_ALIAS_FLAG)
    private val badgeText = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        textAlign = Paint.Align.CENTER
        isFakeBoldText = true
        textSize = 40f
        color = StepPalette.ON_COLOR
    }

    private val bezel = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = GlassTheme.panelSolid }
    private val screen = Paint(Paint.ANTI_ALIAS_FLAG)
    private val win = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xFF20232F.toInt() }
    private val winFront = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xFF2B3042.toInt() }
    private val titleBar = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xFF3A4057.toInt() }
    private val textLine = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = GlassTheme.TEXT_TERTIARY
        strokeWidth = 14f
        strokeCap = Paint.Cap.ROUND
    }
    private val accentFill = Paint(Paint.ANTI_ALIAS_FLAG)
    private val glow = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = 8f
    }
    private val outline = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = 4f
        color = GlassTheme.BORDER
    }
    private val label = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = GlassTheme.TEXT
        textSize = 46f
        isFakeBoldText = true
    }
    private val small = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = GlassTheme.TEXT_SECONDARY
        textSize = 38f
    }
    private val cursorPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xFFFFFFFF.toInt() }
    private val cursorEdge = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        color = 0xFF000000.toInt()
        strokeWidth = 5f
    }
    private val folderPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xFFE5B84B.toInt() }
    private val path = Path()

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val w = MeasureSpec.getSize(widthMeasureSpec)
        val h = if (MeasureSpec.getMode(heightMeasureSpec) == MeasureSpec.EXACTLY) MeasureSpec.getSize(heightMeasureSpec) else (w * 9f / 16f).toInt()
        setMeasuredDimension(w, h)
    }

    private fun r(rect: DesktopRect) = RectF(rect.left, rect.top, rect.right, rect.bottom)

    /** El paso que apunta a este elemento: el actual si lo hay (dos pasos pueden compartir elemento, como apuntar y tocar). */
    private fun stepFor(target: StepTarget): StepProgress? {
        val list = steps.filter { it.step.target == target }
        return list.firstOrNull { it.state == StepState.CURRENT } ?: list.firstOrNull()
    }

    /**
     * Rodea un elemento con el color de su paso: anillo grueso que late si es el actual, fino si está pendiente y solo la insignia
     * con ✓ si ya está hecho. La insignia lleva el número del paso, así que no se depende solo del color (acentos verdes o
     * amarillos, daltonismo). El anillo lleva un halo oscuro para leerse sobre cualquier fondo.
     */
    private fun stepRing(canvas: Canvas, target: StepTarget, rect: RectF, radius: Float = 18f, circle: Boolean = false) {
        val p = stepFor(target) ?: return
        val color = StepPalette.color(p.step.color)
        val current = p.state == StepState.CURRENT
        if (p.state != StepState.DONE) {
            val r = if (circle) rect.width() / 2 else radius
            fun shape(paint: Paint) = if (circle) canvas.drawCircle(rect.centerX(), rect.centerY(), r, paint) else canvas.drawRoundRect(rect, r, r, paint)
            halo.strokeWidth = if (current) 18f else 12f
            shape(halo)
            glow.color = color
            glow.strokeWidth = if (current) 9f else 5f
            glow.alpha = if (current) (170 + 85 * Math.sin(SystemClock.uptimeMillis() / 250.0)).toInt().coerceIn(90, 255) else 140
            shape(glow)
            glow.strokeWidth = 8f
            if (current) postInvalidateOnAnimation()
        }
        val number = steps.indexOfFirst { it.step == p.step } + 1
        val bx = if (circle) rect.centerX() - rect.width() / 2 * 0.7f else rect.left
        val by = if (circle) rect.centerY() - rect.height() / 2 * 0.7f else rect.top
        badgeFill.color = color
        badgeFill.alpha = if (p.state == StepState.PENDING) 170 else 255
        canvas.drawCircle(bx, by, 34f, halo.apply { style = Paint.Style.FILL })
        halo.style = Paint.Style.STROKE
        canvas.drawCircle(bx, by, 29f, badgeFill)
        canvas.drawText(if (p.state == StepState.DONE) "✓" else number.toString(), bx, by + 14f, badgeText)
    }

    private fun tick(c: Challenge) = if (c in desktop.done) "✓ " else ""

    override fun onDraw(canvas: Canvas) {
        val pad = 6 * d
        val sw = width - 2 * pad
        val sh = height - 2 * pad
        val s = min(sw / PracticeDesktop.WIDTH, sh / PracticeDesktop.HEIGHT)
        canvas.drawRoundRect(0f, 0f, width.toFloat(), height.toFloat(), 12 * d, 12 * d, bezel)
        canvas.save()
        canvas.translate(pad + (sw - PracticeDesktop.WIDTH * s) / 2, pad + (sh - PracticeDesktop.HEIGHT * s) / 2)
        canvas.scale(s, s)
        canvas.clipRect(0f, 0f, PracticeDesktop.WIDTH, PracticeDesktop.HEIGHT)
        // Fondo: degradado con el acento.
        screen.shader = android.graphics.LinearGradient(
            0f, 0f, PracticeDesktop.WIDTH, PracticeDesktop.HEIGHT, GlassTheme.accentStart and 0x00FFFFFF or 0x66000000, 0xFF10131C.toInt(),
            android.graphics.Shader.TileMode.CLAMP,
        )
        canvas.drawRect(0f, 0f, PracticeDesktop.WIDTH, PracticeDesktop.HEIGHT, screen)

        // La ventana de detrás primero.
        if (desktop.frontWindow == 0) {
            drawImageWindow(canvas, front = false)
            drawNotesWindow(canvas, front = true)
        } else {
            drawNotesWindow(canvas, front = false)
            drawImageWindow(canvas, front = true)
        }

        // Franja de abajo: botón, carpeta, icono (con su sitio) y diana.
        val button = r(PracticeDesktop.BUTTON)
        accentFill.color = GlassTheme.accent
        canvas.drawRoundRect(button, 20f, 20f, accentFill)
        label.textAlign = Paint.Align.CENTER
        canvas.drawText(tick(Challenge.CLICK) + context.getString(R.string.prac_desktop_button), button.centerX(), button.centerY() + 16f, label)
        stepRing(canvas, StepTarget.BUTTON, RectF(button).apply { inset(-10f, -10f) })

        val folder = r(PracticeDesktop.FOLDER)
        canvas.drawRoundRect(folder, 16f, 16f, folderPaint)
        canvas.drawRoundRect(folder.left, folder.top - 22f, folder.left + 70f, folder.top + 14f, 8f, 8f, folderPaint)
        small.textAlign = Paint.Align.CENTER
        canvas.drawText(tick(Challenge.DRAG) + context.getString(R.string.prac_desktop_folder), folder.centerX(), folder.bottom + 44f, small)
        stepRing(canvas, StepTarget.FOLDER, RectF(folder).apply { inset(-12f, -28f) })

        val half = PracticeDesktop.ICON_SIZE / 2
        val icon = RectF(desktop.iconX - half, desktop.iconY - half, desktop.iconX + half, desktop.iconY + half)
        accentFill.color = 0xFFF4F5FA.toInt()
        canvas.drawRoundRect(icon, 16f, 16f, accentFill)
        accentFill.color = GlassTheme.accent
        canvas.drawRoundRect(icon.left + 20f, icon.top + 24f, icon.right - 20f, icon.bottom - 24f, 8f, 8f, accentFill)
        stepRing(canvas, StepTarget.ICON, RectF(icon).apply { inset(-10f, -10f) })

        // Diana del reto de mover.
        val target = if (Challenge.MOVE in desktop.done) GlassTheme.GREEN else GlassTheme.accent
        glow.color = target
        glow.alpha = 255
        canvas.drawCircle(PracticeDesktop.TARGET_X, PracticeDesktop.TARGET_Y, PracticeDesktop.TARGET_RADIUS, glow)
        accentFill.color = target
        accentFill.alpha = 90
        canvas.drawCircle(PracticeDesktop.TARGET_X, PracticeDesktop.TARGET_Y, PracticeDesktop.TARGET_RADIUS, accentFill)
        accentFill.alpha = 255
        val reach = PracticeDesktop.TARGET_RADIUS + 22f
        stepRing(canvas, StepTarget.MOVE_TARGET, RectF(PracticeDesktop.TARGET_X - reach, PracticeDesktop.TARGET_Y - reach, PracticeDesktop.TARGET_X + reach, PracticeDesktop.TARGET_Y + reach), circle = true)
        small.textAlign = Paint.Align.CENTER
        canvas.drawText(tick(Challenge.MOVE) + context.getString(R.string.prac_desktop_target), PracticeDesktop.TARGET_X, PracticeDesktop.TARGET_Y + PracticeDesktop.TARGET_RADIUS + 54f, small)

        // Menú contextual.
        desktop.menuAt?.let { (mx, my) ->
            val menu = RectF(mx, my, mx + 320f, my + 210f)
            canvas.drawRoundRect(menu, 14f, 14f, winFront)
            canvas.drawRoundRect(menu, 14f, 14f, outline)
            small.textAlign = Paint.Align.LEFT
            listOf(R.string.prac_menu_open, R.string.prac_menu_copy, R.string.prac_menu_paste).forEachIndexed { i, res ->
                canvas.drawText(context.getString(res), menu.left + 28f, menu.top + 64f + i * 60f, small)
            }
        }

        // Teclado simulado.
        if (desktop.keyboardOpen) {
            val kb = RectF(300f, 600f, 1620f, 1040f)
            canvas.drawRoundRect(kb, 20f, 20f, winFront)
            canvas.drawRoundRect(kb, 20f, 20f, outline)
            for (row in 0..3) for (col in 0..11) {
                val kx = kb.left + 30f + col * 106f
                val ky = kb.top + 30f + row * 98f
                canvas.drawRoundRect(kx, ky, kx + 94f, ky + 84f, 10f, 10f, titleBar)
            }
        }

        // Lo último que pasó (3 dedos, menú, soltar…).
        desktop.lastEvent?.let { e ->
            label.textAlign = Paint.Align.CENTER
            val text = context.getString(eventText(e))
            val w = label.measureText(text) + 80f
            canvas.drawRoundRect(PracticeDesktop.WIDTH / 2 - w / 2, 28f, PracticeDesktop.WIDTH / 2 + w / 2, 104f, 38f, 38f, winFront)
            canvas.drawText(text, PracticeDesktop.WIDTH / 2, 82f, label)
        }

        // El cursor.
        canvas.save()
        canvas.translate(desktop.cursorX, desktop.cursorY)
        canvas.scale(2.4f, 2.4f)
        path.reset()
        path.moveTo(0f, 0f); path.lineTo(0f, 20f); path.lineTo(5.5f, 15f); path.lineTo(9.5f, 24f); path.lineTo(13f, 22.5f); path.lineTo(9f, 13.5f); path.lineTo(16f, 13.5f); path.close()
        canvas.drawPath(path, cursorPaint)
        canvas.drawPath(path, cursorEdge)
        canvas.restore()
        canvas.restore()
    }

    private fun eventText(e: PracticeDesktop.Event) = when (e) {
        PracticeDesktop.Event.TASK_VIEW -> R.string.prac_event_task_view
        PracticeDesktop.Event.SHOW_DESKTOP -> R.string.prac_event_show_desktop
        PracticeDesktop.Event.APP_SWITCH -> R.string.prac_event_app_switch
        PracticeDesktop.Event.KEYBOARD_OPEN -> R.string.prac_event_keyboard_open
        PracticeDesktop.Event.KEYBOARD_CLOSE -> R.string.prac_event_keyboard_close
        PracticeDesktop.Event.MENU_OPEN -> R.string.prac_event_menu
        PracticeDesktop.Event.DROPPED -> R.string.prac_event_dropped
        PracticeDesktop.Event.SHAPE -> R.string.prac_event_shape
    }

    private fun drawNotesWindow(canvas: Canvas, front: Boolean) {
        val w = r(PracticeDesktop.WINDOW_NOTES)
        canvas.drawRoundRect(w, 18f, 18f, if (front) winFront else win)
        canvas.drawRoundRect(w.left, w.top, w.right, w.top + 70f, 18f, 18f, titleBar)
        canvas.drawRect(w.left, w.top + 40f, w.right, w.top + 70f, titleBar)
        label.textAlign = Paint.Align.LEFT
        canvas.drawText(context.getString(R.string.prac_desktop_notes) + (if (Challenge.SCROLL in desktop.done) " ✓" else ""), w.left + 28f, w.top + 52f, label)
        // El texto: rayas que suben con el scroll (clip al área de la ventana).
        canvas.save()
        canvas.clipRect(w.left, w.top + 74f, w.right, w.bottom - 6f)
        val offset = desktop.scrollPos / PracticeDesktop.SCROLL_LENGTH.toFloat() * LINES * 44f
        for (i in 0 until LINES + 12) {
            val y = w.top + 110f + i * 44f - offset
            val len = (w.width() - 80f) * (if (i % 5 == 4) 0.55f else if (i % 7 == 3) 0.8f else 1f)
            canvas.drawLine(w.left + 40f, y, w.left + 40f + len, y, textLine)
        }
        canvas.restore()
        stepRing(canvas, StepTarget.NOTES_WINDOW, RectF(w).apply { inset(-4f, -4f) })
    }

    private fun drawImageWindow(canvas: Canvas, front: Boolean) {
        val w = r(PracticeDesktop.WINDOW_IMAGE)
        canvas.drawRoundRect(w, 18f, 18f, if (front) winFront else win)
        canvas.drawRoundRect(w.left, w.top, w.right, w.top + 70f, 18f, 18f, titleBar)
        canvas.drawRect(w.left, w.top + 40f, w.right, w.top + 70f, titleBar)
        label.textAlign = Paint.Align.LEFT
        canvas.drawText(context.getString(R.string.prac_desktop_photo) + (if (Challenge.ZOOM in desktop.done) " ✓" else ""), w.left + 28f, w.top + 52f, label)
        // La foto: un sol y dos montañas que crecen desde el centro de la ventana con el zoom.
        canvas.save()
        canvas.clipRect(w.left, w.top + 74f, w.right, w.bottom - 6f)
        canvas.translate(w.centerX(), w.centerY() + 36f)
        canvas.scale(desktop.imageScale, desktop.imageScale)
        accentFill.color = 0xFFE5B84B.toInt()
        canvas.drawCircle(120f, -110f, 52f, accentFill)
        accentFill.color = GlassTheme.accent
        path.reset()
        path.moveTo(-300f, 200f); path.lineTo(-110f, -70f); path.lineTo(60f, 200f); path.close()
        canvas.drawPath(path, accentFill)
        accentFill.color = 0xFF3A4057.toInt()
        path.reset()
        path.moveTo(-60f, 200f); path.lineTo(110f, 20f); path.lineTo(300f, 200f); path.close()
        canvas.drawPath(path, accentFill)
        accentFill.color = GlassTheme.accent
        canvas.restore()
        stepRing(canvas, StepTarget.IMAGE_WINDOW, RectF(w).apply { inset(-4f, -4f) })
    }

    private companion object {
        const val LINES = 30
    }
}

/**
 * Los colores de los pasos de la práctica (v7.3). Son fijos, no del tema: todos los temas son oscuros y son claros y saturados,
 * así que se leen igual con cualquier fondo y acento. El texto sobre ellos es casi negro ([ON_COLOR]); sobre el escritorio, un
 * halo oscuro ([HALO]) separa el anillo de colores parecidos (un acento verde, la carpeta amarilla). Además cada paso lleva su número.
 */
object StepPalette {
    val ON_COLOR: Int = 0xFF10131A.toInt()
    val HALO: Int = 0xCC10131A.toInt()

    fun color(c: StepColor): Int = when (c) {
        StepColor.GREEN -> 0xFF3DDC84.toInt()
        StepColor.YELLOW -> 0xFFFFD60A.toInt()
        StepColor.BLUE -> 0xFF4DA3FF.toInt()
    }
}
