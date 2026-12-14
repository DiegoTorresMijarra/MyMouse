package dev.mymouse

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.os.Build
import android.os.SystemClock
import android.os.VibrationEffect
import android.os.Vibrator
import android.view.MotionEvent
import android.view.View
import dev.mymouse.core.gesture.OutputAction
import dev.mymouse.core.gesture.TouchInput
import dev.mymouse.core.gesture.TrackpadEngine
import dev.mymouse.core.guide.Challenge
import dev.mymouse.core.guide.GestureDemos
import dev.mymouse.core.guide.PracticeStep
import dev.mymouse.core.guide.Tip
import dev.mymouse.core.guide.TipCenter
import dev.mymouse.core.guide.TipDetector
import dev.mymouse.core.protocol.GestureStatus
import dev.mymouse.core.protocol.SystemGestureCommand

/**
 * Superficie del trackpad: traduce MotionEvent a [TouchInput] (incluidas las muestras históricas),
 * se los pasa al motor (trackpad + modo gestos) y envía las acciones resultantes.
 */
@SuppressLint("ViewConstructor")
class TrackpadView(
    context: Context,
    engine: TrackpadEngine,
    private val send: (OutputAction) -> Unit,
) : View(context) {

    /** Se puede sustituir (p. ej. al cambiar los ajustes); el clic pendiente del anterior se suelta. */
    var interpreter: TrackpadEngine = engine
        set(value) {
            field.onTouch(TouchInput.Cancel(SystemClock.uptimeMillis())).forEach(send)
            removeCallbacks(tick)
            field = value
            value.setArea(width.toFloat(), height.toFloat())
        }

    var connected: Boolean = false
        set(value) {
            field = value
            invalidate()
        }

    private val statusPaint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val density = resources.displayMetrics.density

    val cheatSheet = CheatSheet(density, resources)

    /** Modo ventana: dibuja un borde alrededor del trackpad. */
    var framed: Boolean = false
        set(value) {
            field = value
            invalidate()
        }

    // Cristal: panel (blanco al 6 %, radio 16 en modo ventana; a pantalla completa y sin radio en modo bloqueado) y su borde fino.
    private val panelPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = GlassTheme.PANEL_FILL }
    private val framePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        color = GlassTheme.BORDER
        strokeWidth = resources.displayMetrics.density
    }
    private val panelRect = RectF()
    private var backdropDrawable = GlassTheme.universe(context, trackpad = true)

    /** Con un toque en el punto de estado (solo en modo Bluetooth): abre el diagnóstico. */
    var onStatusDotTap: (() -> Unit)? = null
        set(value) {
            field = value
            invalidate()
        }
    private var dotTouch = false

    /** Texto junto al punto de estado en modo Bluetooth: "Bluetooth · 120 inf/s · 8 ms" (intervalo real entre informes, no un ping). */
    var linkInfo: (() -> String?)? = null
    private val linkPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = GlassTheme.TEXT_SECONDARY
        textSize = 11 * resources.displayMetrics.density
        textAlign = Paint.Align.RIGHT
    }

    private fun inStatusDot(x: Float, y: Float): Boolean {
        val r = 28 * density
        val dx = x - (width - 16 * density)
        val dy = y - 16 * density
        return dx * dx + dy * dy <= r * r
    }

    /**
     * Lo que hay detrás de los paneles de cristal (degradado y trazo del modo gestos), en coordenadas del padre, para que los paneles
     * lo desenfoquen en Android 12+. [w] y [h] son el tamaño del padre.
     */
    fun drawBackdrop(canvas: Canvas, w: Int, h: Int) {
        backdropDrawable.setBounds(0, 0, w, h)
        backdropDrawable.draw(canvas)
        val stroke = interpreter.currentStroke
        if (interpreter.gestureModeActive && stroke.size >= 2) {
            canvas.save()
            canvas.translate(left.toFloat(), top.toFloat())
            strokePath.reset()
            strokePath.moveTo(stroke[0].x, stroke[0].y)
            for (k in 1 until stroke.size) strokePath.lineTo(stroke[k].x, stroke[k].y)
            canvas.drawPath(strokePath, strokePaint)
            canvas.restore()
        }
    }

    /** Modo depuración: minipantalla con los dedos y lista de acciones (null = desactivado). */
    var debugOverlay: DebugOverlay? = null
        set(value) {
            field = value
            invalidate()
        }

    /** Juntar (true) o separar (false) 4 dedos: mostrar u ocultar el panel de widgets. Lo anima [MainActivity]. */
    var onPanelGesture: (Boolean) -> Unit = {}

    /** Doble toque con 4 dedos: abrir el teclado (docs/spec-v6-teclado.md §3). Lo resuelve [MainActivity]. */
    var onKeyboardGesture: () -> Unit = {}

    /** Suelta lo que haya a medias (clic pendiente, arrastre, modo gestos) al entrar en el modo teclado. */
    fun cancelTouches() {
        interpreter.onTouch(TouchInput.Cancel(SystemClock.uptimeMillis())).forEach(::emit)
        removeCallbacks(tick)
        invalidate()
    }

    /** ¿Hay toolbox en el PC? Si no (sin conexión o por Bluetooth), 4 dedos ↑ / ↓ solo avisan con [toolboxUnavailableRes]. */
    var toolboxAvailable: () -> Boolean = { true }
    var toolboxUnavailableRes: () -> Int = { R.string.no_pc_connection }

    /** ¿Puede el destino hacer los gestos de 3 dedos de Windows? Si no (sin conexión), solo se anotan en depuración. */
    var systemGesturesAvailable: () -> Boolean = { true }

    // ---- Demos y plantilla de la zona de práctica (docs/spec-v7-guia.md §2.8) ----

    /** false = ignora los dedos reales (durante la demo solo mandan los dedos fantasma, que no pasan por el motor de esta vista). */
    var acceptsTouch = true

    /** Los dedos fantasma de la demo en curso (posiciones en píxeles de esta vista). Vacío = sin demo. */
    var ghostFingers: Map<Int, GestureDemos.Pt> = emptyMap()
        set(value) {
            field = value
            invalidate()
        }
    private val ghostPaint = Paint(Paint.ANTI_ALIAS_FLAG)

    /**
     * Bandas del trackpad que tapan los controles (arriba) y el prompter (abajo) en la zona de práctica: la plantilla, los dedos fantasma
     * y los avisos se colocan en el hueco que queda entre las dos, para que nada del gesto quede debajo.
     */
    var insetTop = 0
        set(value) {
            field = value
            templateCache = null
            invalidate()
        }
    var insetBottom = 0
        set(value) {
            field = value
            templateCache = null
            invalidate()
        }

    /** Alto del hueco libre (el que usan la demo y la plantilla). */
    val freeHeight: Int get() = (height - insetTop - insetBottom).coerceAtLeast(1)

    /** Se avisa cuando empieza (true) o acaba (false) un toque en el trackpad: el prompter se atenúa mientras se toca. */
    var onTouching: ((Boolean) -> Unit)? = null

    /** Se pidió la toolbox (4 dedos ↑/↓) sin tenerla; recibe cuánto dura el aviso que se acaba de mostrar (spec v7.8 §3.1). */
    var onToolboxUnavailable: (noticeMs: Long) -> Unit = {}

    /** false = sin el punto de estado ni la cifra del enlace (donde los controles ocupan esa esquina). */
    var showStatusDot = true
        set(value) {
            field = value
            invalidate()
        }

    private fun drawGhostFingers(canvas: Canvas) {
        canvas.save()
        canvas.translate(0f, insetTop.toFloat())
        ghostPaint.color = GlassTheme.accent
        for (p in ghostFingers.values) {
            ghostPaint.alpha = 70
            canvas.drawCircle(p.x, p.y, 26 * density, ghostPaint)
            ghostPaint.alpha = 220
            canvas.drawCircle(p.x, p.y, 13 * density, ghostPaint)
        }
        canvas.restore()
    }

    /**
     * La plantilla del gesto en el turno del usuario: los dedos y trayectorias de la demo, en semitransparente, con el color y el
     * número de cada paso. No captura toques (los toques siguen yendo al motor) y se atenúa mientras se toca. [templateStep] es el
     * paso en curso: se anima y se ve más fuerte que los demás. Null = sin plantilla.
     */
    var templateChallenge: Challenge? = null
        set(value) {
            field = value
            templateCache = null
            invalidate()
        }
    var templateStep: PracticeStep? = null
        set(value) {
            field = value
            invalidate()
        }
    private var templateCache: List<GestureDemos.Segment>? = null
    private var templateCacheSize = 0 to 0
    private var templateTouching = false
    private val templatePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
        strokeWidth = 3 * density
    }
    private val templateFill = Paint(Paint.ANTI_ALIAS_FLAG)
    private val templateText = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        textAlign = Paint.Align.CENTER
        isFakeBoldText = true
        textSize = 11 * resources.displayMetrics.scaledDensity
        color = StepPalette.ON_COLOR
    }
    private val templatePath = Path()
    private val templateDash = android.graphics.DashPathEffect(floatArrayOf(10 * density, 8 * density), 0f)

    private fun trackTemplateTouch(event: MotionEvent) {
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN, MotionEvent.ACTION_POINTER_DOWN, MotionEvent.ACTION_MOVE -> if (!templateTouching) {
                templateTouching = true
                invalidate()
            }

            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                templateTouching = false
                invalidate()
            }
        }
    }

    private fun template(): List<GestureDemos.Segment> {
        val c = templateChallenge ?: return emptyList()
        val size = width to freeHeight
        templateCache?.let { if (templateCacheSize == size) return it }
        return GestureDemos.template(c, width.toFloat(), freeHeight.toFloat()).also {
            templateCache = it
            templateCacheSize = size
        }
    }

    private fun drawTemplate(canvas: Canvas, now: Long) {
        if (width == 0 || height == 0) return
        val segments = template()
        val steps = segments.map { it.step }.distinct()
        val active = templateStep ?: steps.firstOrNull()
        val phase = (now % TEMPLATE_PERIOD_MS) / TEMPLATE_PERIOD_MS.toFloat()
        val dim = if (templateTouching) 0.25f else 1f
        for (seg in segments) {
            val isActive = seg.step == active
            val color = StepPalette.color(seg.step.color)
            val strength = (if (isActive) 1f else 0.45f) * dim
            templatePaint.color = color
            templateFill.color = color
            val fingers = seg.from.size
            // La trayectoria de cada dedo: línea de puntos de la salida a la llegada (o la forma entera).
            templatePaint.alpha = (110 * strength).toInt()
            templatePaint.pathEffect = templateDash
            val path = seg.path
            for (i in 0 until fingers) {
                if (path != null) {
                    templatePath.reset()
                    path.forEachIndexed { k, p -> if (k == 0) templatePath.moveTo(p.x, p.y) else templatePath.lineTo(p.x, p.y) }
                    canvas.drawPath(templatePath, templatePaint)
                } else if (seg.kind == GestureDemos.Kind.STROKE) {
                    canvas.drawLine(seg.from[i].x, seg.from[i].y, seg.to[i].x, seg.to[i].y, templatePaint)
                }
            }
            templatePaint.pathEffect = null
            // Los dedos: en la salida un círculo de contorno; en la llegada un dedo lleno (o, si el gesto es un toque, un pulso).
            for (i in 0 until fingers) {
                val from = seg.from[i]
                templatePaint.alpha = (170 * strength).toInt()
                canvas.drawCircle(from.x, from.y, 15 * density, templatePaint)
                when (seg.kind) {
                    GestureDemos.Kind.STROKE -> {
                        val to = path?.lastOrNull() ?: seg.to[i]
                        templateFill.alpha = (70 * strength).toInt()
                        canvas.drawCircle(to.x, to.y, 15 * density, templateFill)
                        if (isActive && !templateTouching) {
                            // Un dedo que recorre el trazo una y otra vez, suave, con una pausa al final.
                            val u = ease((phase / 0.75f).coerceIn(0f, 1f))
                            val pos = along(seg, i, u)
                            templateFill.alpha = 150
                            canvas.drawCircle(pos.x, pos.y, 12 * density, templateFill)
                        }
                    }

                    GestureDemos.Kind.TAP -> if (isActive && !templateTouching) {
                        val u = (phase * 2f) % 1f
                        templatePaint.alpha = (200 * (1 - u)).toInt()
                        canvas.drawCircle(from.x, from.y, (15 + 16 * u) * density, templatePaint)
                        templateFill.alpha = 110
                        canvas.drawCircle(from.x, from.y, 9 * density, templateFill)
                    } else {
                        templateFill.alpha = (70 * strength).toInt()
                        canvas.drawCircle(from.x, from.y, 9 * density, templateFill)
                    }

                    GestureDemos.Kind.HOLD -> {
                        templateFill.alpha = (90 * strength).toInt()
                        canvas.drawCircle(from.x, from.y, 12 * density, templateFill)
                    }
                }
            }
            // El número del paso, con el color del paso, junto a la salida del primer dedo (solo si el gesto tiene varios pasos).
            if (steps.size > 1) {
                val p = seg.from.first()
                val cx = p.x
                val cy = (p.y - 26 * density).coerceAtLeast(14 * density)
                templateFill.alpha = (230 * strength).toInt()
                canvas.drawCircle(cx, cy, 10 * density, templateFill)
                templateText.alpha = (255 * strength).toInt()
                canvas.drawText((steps.indexOf(seg.step) + 1).toString(), cx, cy + templateText.textSize / 3, templateText)
            }
        }
        // Se anima sola mientras no se toca.
        if (!templateTouching) postInvalidateOnAnimation()
    }

    private fun ease(u: Float) = u * u * (3 - 2 * u)

    /** Dónde está el dedo [i] del trozo [seg] cuando ha recorrido la fracción [u] de su trayectoria. */
    private fun along(seg: GestureDemos.Segment, i: Int, u: Float): GestureDemos.Pt {
        val path = seg.path
        if (path != null && path.size > 1) {
            val k = (u * (path.size - 1)).toInt().coerceIn(0, path.size - 2)
            val f = u * (path.size - 1) - k
            return GestureDemos.Pt(path[k].x + (path[k + 1].x - path[k].x) * f, path[k].y + (path[k + 1].y - path[k].y) * f)
        }
        val a = seg.from[i]
        val b = seg.to[i]
        return GestureDemos.Pt(a.x + (b.x - a.x) * u, a.y + (b.y - a.y) * u)
    }

    // ---- Consejos al vuelo (docs/spec-v7-guia.md §2.7) ----

    // ---- Pista de la zona de ratón (v7.3): texto gris en cursiva en el centro; no captura toques y se aparta mientras se toca ----

    /** Texto de pista para quien no sabe qué es este panel (zona de práctica). null = sin pista. */
    var padHint: String? = null
        set(value) {
            field = value
            hintLayout = null
            invalidate()
        }
    private var hintLayout: android.text.StaticLayout? = null
    private var hintLayoutWidth = 0
    private var hintTouching = false
    private var hintLastTouchAt = 0L
    private val hintPaint = android.text.TextPaint(Paint.ANTI_ALIAS_FLAG).apply {
        color = GlassTheme.TEXT_TERTIARY
        textSize = 16 * resources.displayMetrics.scaledDensity
        typeface = android.graphics.Typeface.create(android.graphics.Typeface.DEFAULT, android.graphics.Typeface.ITALIC)
    }

    private fun trackHintTouch(event: MotionEvent) {
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN, MotionEvent.ACTION_POINTER_DOWN, MotionEvent.ACTION_MOVE -> {
                if (!hintTouching) invalidate()
                hintTouching = true
                hintLastTouchAt = SystemClock.uptimeMillis()
            }

            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                hintTouching = false
                hintLastTouchAt = SystemClock.uptimeMillis()
                invalidate()
            }
        }
    }

    /** Se desvanece al empezar a tocar y vuelve, más tenue, un par de segundos después de levantar los dedos. */
    private fun drawPadHint(canvas: Canvas, now: Long) {
        val text = padHint ?: return
        val maxWidth = (width - 48 * density).toInt().coerceAtLeast(1)
        if (hintLayout == null || hintLayoutWidth != maxWidth) {
            hintLayout = android.text.StaticLayout.Builder.obtain(text, 0, text.length, hintPaint, maxWidth)
                .setAlignment(android.text.Layout.Alignment.ALIGN_CENTER).build()
            hintLayoutWidth = maxWidth
        }
        val idle = now - hintLastTouchAt
        val fade = when {
            hintTouching -> 0f
            hintLastTouchAt == 0L -> 1f
            else -> ((idle - HINT_RETURN_AFTER_MS) / HINT_FADE_MS.toFloat()).coerceIn(0f, 1f)
        }
        if (fade <= 0f) {
            if (!hintTouching) postInvalidateDelayed((HINT_RETURN_AFTER_MS - idle).coerceAtLeast(16L)) // vuelve sola
            return
        }
        hintPaint.alpha = (200 * fade).toInt()
        val layout = hintLayout ?: return
        canvas.save()
        canvas.translate((width - layout.width) / 2f, insetTop + (freeHeight - layout.height) / 2f)
        layout.draw(canvas)
        canvas.restore()
        if (fade < 1f) postInvalidateOnAnimation()
    }

    /** Qué consejos ya salieron y si se muestran; null = sin consejos (p. ej. en el asistente de emparejado). */
    var tipCenter: TipCenter? = null

    /** En la zona de práctica no se sugiere "prueba la zona de práctica". */
    var inPractice = false

    /** Un consejo se acaba de mostrar: la pantalla guarda que ya salió. */
    var onTipShown: (Tip) -> Unit = {}

    private var tipDetector: TipDetector? = null
    private var tipText: String? = null
    private var tipUntil = 0L
    private val tipPaint = android.text.TextPaint(Paint.ANTI_ALIAS_FLAG).apply {
        color = GlassTheme.TEXT
        textSize = 15 * resources.displayMetrics.density
    }

    private fun offerTip(tip: Tip) {
        val shown = tipCenter?.offer(tip, inPractice) ?: return
        tipText = UiText.tip(context, shown)
        tipUntil = SystemClock.uptimeMillis() + TIP_MS
        invalidate()
        onTipShown(shown)
    }

    /** Envía al PC y, si el modo depuración está activo, lo anota. */
    private fun emit(action: OutputAction) {
        tipDetector?.onOutput(action)?.let(::offerTip)
        send(action)
        debugOverlay?.onAction(action, SystemClock.uptimeMillis())
        when (action) {
            is OutputAction.WidgetPanel -> onPanelGesture(action.show)
            is OutputAction.SystemGesture -> if (!systemGesturesAvailable() && action.command.isStart()) {
                noteDebug(context.getString(R.string.trackpad_pc_needs_3_1))
            }
            is OutputAction.FourFingerSwipe -> if (!toolboxAvailable()) {
                showNotice(context.getString(toolboxUnavailableRes()))
                onToolboxUnavailable(RESULT_MS)
            }
            is OutputAction.FourFingerDoubleTap -> onKeyboardGesture()
            is OutputAction.GestureMode -> {
                if (action.active) vibrate()
                invalidate()
            }
            is OutputAction.Gesture -> {
                lastGesture = action.name
                val item = gestureItems().firstOrNull { it.name == action.name }
                showResult(
                    "${ShapeStore.label(context, action.name)}${item?.help?.takeIf { it.isNotEmpty() }?.let { " → $it" } ?: ""}",
                    ok = true,
                )
            }
            is OutputAction.GestureRejected -> showResult(UiText.reject(context, action.reason, action.other), ok = false)
            else -> Unit
        }
    }

    // ---- Modo gestos ----

    /** Formas guardadas en el móvil (activas, miniaturas). */
    var shapeStore: ShapeStore? = null

    /** Última lista de formas recibida del PC (null = ninguna: sin conexión o PC sin modo gestos). */
    var hostGestureList: dev.mymouse.core.protocol.Message.GestureList? = null
        set(value) {
            field = value
            invalidate()
        }

    private val gestureSheet = GestureSheet(density, resources)
    private var lastGesture: String? = null
    private var resultText: String? = null
    private var resultOk = true
    private var resultUntil = 0L

    private fun gestureItems(): List<GestureSheet.Item> =
        shapeStore?.let { GestureSheet.items(context, it, hostGestureList?.entries) } ?: emptyList()

    private fun showResult(text: String, ok: Boolean) {
        resultText = text
        resultOk = ok
        resultUntil = SystemClock.uptimeMillis() + RESULT_MS
        invalidate()
    }

    /** Lo que se dice de una forma sin acción (recurso): "sin acción en el PC" por USB; por Bluetooth las acciones son del móvil. */
    var unassignedRes: Int = R.string.trackpad_unassigned_pc

    /** Respuesta del PC a la última forma: solo se avisa si no se ha ejecutado. */
    fun showGestureStatus(status: GestureStatus) {
        when (status) {
            GestureStatus.EXECUTED -> Unit
            GestureStatus.UNASSIGNED -> showResult(context.getString(R.string.trackpad_shape_unassigned, lastGesture?.let { ShapeStore.label(context, it) } ?: context.getString(R.string.shape_generic), context.getString(unassignedRes)), ok = false)
            GestureStatus.ERROR -> showResult(context.getString(R.string.trackpad_pc_not_run), ok = false)
        }
    }

    /** Aviso de 1,5 s sobre el trackpad (p. ej. el PC no ha ejecutado un widget). */
    fun showNotice(text: String) = showResult(text, ok = false)

    /** Anota en el modo depuración algo que no viene del trackpad (acciones del panel de widgets). */
    fun noteDebug(text: String) {
        debugOverlay?.let {
            it.note(text, SystemClock.uptimeMillis())
            invalidate()
        }
    }

    private fun vibrate() {
        val vibrator = context.getSystemService(Vibrator::class.java) ?: return
        try {
            vibrator.vibrate(VibrationEffect.createOneShot(40, VibrationEffect.DEFAULT_AMPLITUDE))
        } catch (e: SecurityException) {
            // Sin permiso de vibración: no es imprescindible.
        }
    }

    /** Se cambió el tema en Ajustes: el acento del borde del modo gestos y el fondo con el que se desenfoca (docs/spec-v4.8-temas.md §3). */
    fun onThemeChanged() {
        gestureBorder.color = GlassTheme.accent
        backdropDrawable = GlassTheme.universe(context, trackpad = true)
        invalidate()
    }

    private val gestureBorder = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        color = GlassTheme.accent
        strokeWidth = 3 * resources.displayMetrics.density
    }
    private val strokePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        color = GlassTheme.TEXT
        strokeWidth = 5 * resources.displayMetrics.density
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }
    private val resultPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        textSize = 20 * resources.displayMetrics.density
        textAlign = Paint.Align.CENTER
        isFakeBoldText = true
    }
    private val resultBg = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = GlassTheme.panelSolid }
    private val strokePath = Path()

    /** Mostrar la chuleta de gestos en el centro. */
    var showCheatSheet: Boolean = true
        set(value) {
            field = value
            invalidate()
        }

    private val tick = Runnable {
        interpreter.onTick(SystemClock.uptimeMillis()).forEach(::emit)
        scheduleTick()
    }

    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (!acceptsTouch) return true
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> onTouching?.invoke(true)
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> onTouching?.invoke(false)
        }
        if (padHint != null) trackHintTouch(event)
        if (templateChallenge != null) trackTemplateTouch(event)
        if (event.actionMasked == MotionEvent.ACTION_DOWN && Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            // Recibir eventos en cuanto llegan, sin esperar al vsync (Android 11+).
            requestUnbufferedDispatch(event)
        }

        // Toque en el punto de estado (solo con [onStatusDotTap]): no llega al motor del trackpad.
        val dotTap = onStatusDotTap
        if (dotTap != null) {
            if (event.actionMasked == MotionEvent.ACTION_DOWN) dotTouch = inStatusDot(event.x, event.y)
            if (dotTouch) {
                if (event.actionMasked == MotionEvent.ACTION_UP && inStatusDot(event.x, event.y)) dotTap()
                if (event.actionMasked == MotionEvent.ACTION_UP || event.actionMasked == MotionEvent.ACTION_CANCEL) dotTouch = false
                return true
            }
        }

        val debug = debugOverlay
        for (input in toInputs(event)) {
            debug?.onTouch(input)
            tipDetector?.onTouch(input)?.let(::offerTip)
            interpreter.onTouch(input).forEach(::emit)
        }
        scheduleTick()
        if (debug != null || interpreter.gestureModeActive) invalidate()
        return true
    }

    private fun toInputs(e: MotionEvent): List<TouchInput> {
        val i = e.actionIndex
        return when (e.actionMasked) {
            MotionEvent.ACTION_DOWN, MotionEvent.ACTION_POINTER_DOWN ->
                listOf(TouchInput.Down(e.getPointerId(i), e.getX(i), e.getY(i), e.eventTime))

            MotionEvent.ACTION_UP, MotionEvent.ACTION_POINTER_UP ->
                listOf(TouchInput.Up(e.getPointerId(i), e.getX(i), e.getY(i), e.eventTime))

            MotionEvent.ACTION_MOVE -> buildList {
                // Android agrupa varias muestras por frame: procesarlas todas da más resolución.
                val last = e.pointerCount - 1
                for (h in 0 until e.historySize) {
                    for (p in 0..last) {
                        add(TouchInput.Move(e.getPointerId(p), e.getHistoricalX(p, h), e.getHistoricalY(p, h), e.getHistoricalEventTime(h), p == last))
                    }
                }
                for (p in 0..last) {
                    add(TouchInput.Move(e.getPointerId(p), e.getX(p), e.getY(p), e.eventTime, p == last))
                }
            }

            MotionEvent.ACTION_CANCEL -> listOf(TouchInput.Cancel(e.eventTime))
            else -> emptyList()
        }
    }

    /** MotionEvent.eventTime usa la base de uptimeMillis, igual que postDelayed. */
    private fun scheduleTick() {
        removeCallbacks(tick)
        val deadline = interpreter.nextDeadlineMs ?: return
        postDelayed(tick, (deadline - SystemClock.uptimeMillis()).coerceAtLeast(0))
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        interpreter.setArea(w.toFloat(), h.toFloat()) // para normalizar el trazo que se envía al PC
        val dpi = resources.displayMetrics.xdpi.takeIf { it > 0f } ?: resources.displayMetrics.densityDpi.toFloat()
        tipDetector = TipDetector(dpi / 25.4f, w.toFloat(), h.toFloat()) // los umbrales de los consejos van en milímetros
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        val gestureMode = interpreter.gestureModeActive
        val panelRadius = if (framed) GlassTheme.dp(context, GlassTheme.RADIUS_PANEL) else 0f
        panelRect.set(0f, 0f, width.toFloat(), height.toFloat())
        canvas.drawRoundRect(panelRect, panelRadius, panelRadius, panelPaint)
        if (gestureMode) {
            val list = hostGestureList
            val note = when {
                !connected -> context.getString(R.string.trackpad_shapes_offline)
                list == null -> context.getString(R.string.trackpad_pc_no_gesture_mode)
                else -> null
            }
            gestureSheet.draw(canvas, width, height, gestureItems(), list?.context ?: "", note, null, debugOverlay?.occupiedArea(width, height))
        } else if (showCheatSheet) {
            cheatSheet.draw(canvas, width, height, debug = debugOverlay?.occupiedArea(width, height))
        }
        debugOverlay?.let {
            it.draw(canvas, width, height, SystemClock.uptimeMillis(), connected)
            if (it.animating) postInvalidateDelayed(50) // trazos y textos que se desvanecen
        }
        if (gestureMode) {
            val inset = gestureBorder.strokeWidth / 2
            canvas.drawRoundRect(inset, inset, width - inset, height - inset, panelRadius, panelRadius, gestureBorder)
            val stroke = interpreter.currentStroke
            if (stroke.size >= 2) {
                strokePath.reset()
                strokePath.moveTo(stroke[0].x, stroke[0].y)
                for (k in 1 until stroke.size) strokePath.lineTo(stroke[k].x, stroke[k].y)
                canvas.drawPath(strokePath, strokePaint)
            }
        }
        val now = SystemClock.uptimeMillis()
        val text = resultText
        if (text != null && now < resultUntil) {
            resultPaint.color = if (resultOk) GlassTheme.GREEN else GlassTheme.AMBER
            val tw = resultPaint.measureText(text)
            val cy = insetTop + freeHeight * 0.82f
            canvas.drawRoundRect(
                width / 2f - tw / 2 - 16 * density, cy - 30 * density, width / 2f + tw / 2 + 16 * density, cy + 14 * density,
                12 * density, 12 * density, resultBg.apply { color = GlassTheme.panelSolid },
            )
            canvas.drawRoundRect(
                width / 2f - tw / 2 - 16 * density, cy - 30 * density, width / 2f + tw / 2 + 16 * density, cy + 14 * density,
                12 * density, 12 * density, framePaint,
            )
            canvas.drawText(text, width / 2f, cy, resultPaint)
            postInvalidateDelayed(resultUntil - now)
        }
        if (padHint != null && !gestureMode) drawPadHint(canvas, now)
        if (templateChallenge != null && ghostFingers.isEmpty()) {
            canvas.save()
            canvas.translate(0f, insetTop.toFloat())
            drawTemplate(canvas, now)
            canvas.restore()
        }
        if (ghostFingers.isNotEmpty()) drawGhostFingers(canvas)
        val tip = tipText
        if (tip != null && now < tipUntil) {
            drawTip(canvas, tip)
            postInvalidateDelayed(tipUntil - now)
        }
        if (framed && !gestureMode) {
            val inset = framePaint.strokeWidth / 2
            canvas.drawRoundRect(inset, inset, width - inset, height - inset, panelRadius, panelRadius, framePaint)
        }
        if (!showStatusDot) return
        // Indicador discreto de estado: verde = conectado, gris = desconectado.
        statusPaint.color = if (connected) GlassTheme.GREEN else GlassTheme.TEXT_TERTIARY
        val r = 5 * density
        canvas.drawCircle(width - 16 * density, 16 * density, r, statusPaint)
        val info = if (connected) linkInfo?.invoke() else null
        debugOverlay?.linkInfo = info
        if (info != null) canvas.drawText(info, width - 30 * density, 16 * density + linkPaint.textSize / 3, linkPaint)
        if (linkInfo != null) postInvalidateDelayed(500) // la cifra se refresca sola
        if (onStatusDotTap != null) canvas.drawCircle(width - 16 * density, 16 * density, r + 4 * density, framePaint) // se puede tocar
    }

    /** El consejo: una tarjeta con el texto en varias líneas, arriba del trackpad. */
    private fun drawTip(canvas: Canvas, text: String) {
        val pad = 14 * density
        val maxW = (width - 48 * density).toInt().coerceAtLeast(100)
        val layout = android.text.StaticLayout.Builder.obtain(text, 0, text.length, tipPaint, maxW).build()
        val left = (width - layout.width) / 2f
        val top = 36 * density + insetTop
        val card = RectF(left - pad, top - pad / 2, left + layout.width + pad, top + layout.height + pad / 2)
        resultBg.color = GlassTheme.panelSolid
        canvas.drawRoundRect(card, 12 * density, 12 * density, resultBg)
        framePaint.color = GlassTheme.accent
        canvas.drawRoundRect(card, 12 * density, 12 * density, framePaint)
        framePaint.color = GlassTheme.BORDER
        canvas.save()
        canvas.translate(left, top)
        layout.draw(canvas)
        canvas.restore()
    }

    /** Primer mensaje de cada gesto de 3 dedos (el cambio de app envía varios). */
    private fun SystemGestureCommand.isStart() =
        this == SystemGestureCommand.TASK_VIEW || this == SystemGestureCommand.SHOW_DESKTOP ||
            this == SystemGestureCommand.APP_SWITCH_START

    private companion object {
        const val RESULT_MS = 1_500L
        const val TIP_MS = 6_000L
        const val HINT_RETURN_AFTER_MS = 2_500L
        const val HINT_FADE_MS = 600L

        /** Lo que tarda el dedo de la plantilla en recorrer el trazo y volver a empezar. */
        const val TEMPLATE_PERIOD_MS = 2_800L
    }

    override fun onDetachedFromWindow() {
        removeCallbacks(tick)
        super.onDetachedFromWindow()
    }
}
