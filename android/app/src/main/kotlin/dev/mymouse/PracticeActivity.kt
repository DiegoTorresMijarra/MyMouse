package dev.mymouse

import android.app.Activity
import android.content.Context
import android.content.Intent
import android.graphics.Color
import android.graphics.Typeface
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.HorizontalScrollView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import dev.mymouse.core.gesture.OutputAction
import dev.mymouse.core.gesture.TrackpadEngine
import dev.mymouse.core.guide.Challenge
import dev.mymouse.core.guide.DemoRunner
import dev.mymouse.core.guide.GestureDemos
import dev.mymouse.core.guide.PracticeDesktop
import dev.mymouse.core.guide.PracticeFlow
import dev.mymouse.core.guide.PracticePhase
import dev.mymouse.core.guide.StepProgress
import dev.mymouse.core.guide.StepState
import dev.mymouse.core.guide.TipCenter
import dev.mymouse.core.protocol.GestureListEntry
import dev.mymouse.core.protocol.Message

/**
 * «¿Cómo funciona MyMouse?» (docs/spec-v7-guia.md §2.6 y §2.8): un escritorio simulado dentro del móvil, sin PC.
 * Arriba el monitor en miniatura ([DesktopView]); abajo el trackpad de verdad ([TrackpadView] con el mismo `TrackpadEngine`), conectado
 * a un destino falso (el [PracticeDesktop]). Qué evento supera cada gesto lo decide `core`; aquí solo se dibuja.
 *
 * v7.4: cada gesto tiene una demo (botón Play): dedos fantasma sobre el trackpad y su efecto en un escritorio de mentira
 * ([DemoRunner]); al acabar le toca al usuario, con la plantilla del gesto sobre el trackpad. El orden de los pasos lo lleva
 * [PracticeFlow] (Intro → Demo → Turno del usuario → Hecho o Saltado, con Atrás, Repetir y Siguiente); esta clase solo lo dibuja.
 * El reto de 3 dedos sigue siendo opcional y lleva su aviso: el sistema puede quedarse con esos gestos.
 */
class PracticeActivity : Activity() {

    private lateinit var settings: AppSettings
    private lateinit var desktop: PracticeDesktop
    private lateinit var flow: PracticeFlow
    private lateinit var desktopView: DesktopView
    private lateinit var trackpad: TrackpadView
    private lateinit var stepsBox: LinearLayout
    private lateinit var titleText: TextView
    private lateinit var statusText: TextView
    private lateinit var noteText: TextView
    private lateinit var details: ScrollView
    private lateinit var chips: LinearLayout
    private lateinit var controls: LinearLayout
    private lateinit var panel: LinearLayout
    private lateinit var backButton: Button
    private lateinit var playButton: Button
    private lateinit var moveOnButton: Button
    private lateinit var screen: GlassTheme.Screen
    private var keepPracticing = false
    private var shownSteps: Pair<Challenge, List<StepProgress>>? = null
    private val density get() = resources.displayMetrics.density

    // La demo en curso: el escritorio que la dibuja sustituye al del usuario mientras dura.
    private var runner: DemoRunner? = null
    private var demoStartMs = 0L
    private val ui = Handler(Looper.getMainLooper())
    private val demoFrame = object : Runnable {
        override fun run() {
            val r = runner ?: return
            r.advance(SystemClock.uptimeMillis() - demoStartMs)
            trackpad.ghostFingers = r.ghosts
            desktopView.invalidate()
            refreshSteps()
            if (r.finished) endDemo() else ui.postDelayed(this, FRAME_MS)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        settings = AppSettings.load(this)
        val shapes = ShapeStore(this)
        val shapesEnabled = settings.gestureFingers == 4 && shapes.enabled.isNotEmpty()
        val saved = settings.guideChallenges
        // Si ya se completó todo lo obligatorio, la práctica empieza de cero (lo guardado se conserva).
        val allSaved = Challenge.required(shapesEnabled).all { it in saved }
        desktop = PracticeDesktop(shapesEnabled, initiallyDone = if (allSaved) emptySet() else saved)
        flow = PracticeFlow(desktop.challenges, desktop.done, start = savedInstanceState?.getString(KEY_CHALLENGE)?.let { id -> Challenge.entries.firstOrNull { it.id == id } })

        val landscape = resources.displayMetrics.widthPixels > resources.displayMetrics.heightPixels
        val screenHeight = resources.displayMetrics.heightPixels

        screen = GlassTheme.Screen(this, getString(R.string.prac_title), scrollable = false)
        desktopView = DesktopView(this, desktop)
        titleText = GlassTheme.text(this, "", 16f, GlassTheme.TEXT, bold = true)
        statusText = GlassTheme.text(this, "", 14f, GlassTheme.TEXT_SECONDARY)
        noteText = GlassTheme.text(this, "", 12f, GlassTheme.AMBER).apply { setPadding(0, (8 * density).toInt(), 0, 0) }
        stepsBox = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        chips = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        // Título, estado, pasos y aviso del gesto: con tope de altura (si no, en móviles bajos se comerían el trackpad) y desplazables.
        details = CappedScrollView(this, (screenHeight * (if (landscape) 0.25f else 0.24f)).toInt()).apply {
            isVerticalScrollBarEnabled = false
            addView(LinearLayout(this@PracticeActivity).apply {
                orientation = LinearLayout.VERTICAL
                addView(titleText)
                addView(statusText, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = (2 * density).toInt() })
                addView(stepsBox, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = (6 * density).toInt() })
                addView(noteText)
            })
        }
        // Los controles, fuera del scroll: siempre a la vista. Atrás · Play/Repetir · Saltar o Siguiente.
        backButton = controlButton(getString(R.string.prac_back)) { goBack() }
        playButton = controlButton("") { playDemo() }
        moveOnButton = controlButton("") { moveOn() }
        controls = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            addView(backButton)
            addView(playButton)
            addView(moveOnButton)
        }
        panel = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            background = GlassTheme.cardDrawable(this@PracticeActivity)
            val p = (12 * density).toInt()
            setPadding(p, p, p, p)
            addView(HorizontalScrollView(this@PracticeActivity).apply { isHorizontalScrollBarEnabled = false; addView(chips) })
            addView(details, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = (8 * density).toInt() })
            addView(controls, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = (4 * density).toInt() })
        }

        val engineConfig = settings.trackpadConfig().copy(windowsGestures = true) // los retos de 3 dedos se tienen que poder superar
        val recognizer = if (shapesEnabled) shapes.recognizer(minSizePx = 40 * density) else null
        trackpad = TrackpadView(this, TrackpadEngine(if (recognizer == null) engineConfig.copy(gestureFingers = 0) else engineConfig, recognizer), ::onAction).apply {
            connected = true
            showCheatSheet = false
            framed = true
            shapeStore = shapes
            hostGestureList = Message.GestureList("", shapes.enabled.map { GestureListEntry(it, "", false) })
            tipCenter = TipCenter(settings.tipsShown, settings.showTips)
            inPractice = true
            onTipShown = { tip -> updateSettings { it.copy(tipsShown = it.tipsShown + tip) } }
        }

        val m = (8 * density).toInt()
        if (landscape) {
            val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
            val left = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
            left.addView(desktopView, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
            left.addView(panel, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = m })
            row.addView(left, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MATCH_PARENT, 1f))
            row.addView(trackpad, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MATCH_PARENT, 1f).apply { marginStart = m })
            screen.content.addView(row, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
        } else {
            val maxDesktop = (screenHeight * 0.26f).toInt()
            screen.content.addView(desktopView, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, maxDesktop))
            screen.content.addView(panel, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = m })
            screen.content.addView(trackpad, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f).apply { topMargin = m })
        }
        refreshPanel()
        screen.setContentView()
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        outState.putString(KEY_CHALLENGE, flow.challenge.id)
    }

    override fun onPause() {
        stopDemo()
        super.onPause()
    }

    override fun onDestroy() {
        ui.removeCallbacks(demoFrame)
        super.onDestroy()
    }

    // ---- Demo ----

    private fun playDemo() {
        if (trackpad.width == 0 || trackpad.height == 0) return
        stopDemo()
        trackpad.cancelTouches() // lo que el usuario dejara a medias no se mezcla con la demo
        flow.play()
        val demo = GestureDemos.build(flow.challenge, trackpad.width.toFloat(), trackpad.height.toFloat())
        runner = DemoRunner(demo).also { desktopView.desktop = it.desktop }
        demoStartMs = SystemClock.uptimeMillis()
        refreshPanel()
        ui.post(demoFrame)
    }

    /** Corta la demo en curso (si la hay) y devuelve el escritorio y el trackpad al usuario. */
    private fun stopDemo() {
        ui.removeCallbacks(demoFrame)
        if (runner == null) return
        runner = null
        desktopView.desktop = desktop
        trackpad.ghostFingers = emptyMap()
        flow.cancelDemo()
        refreshPanel()
    }

    /** La demo ha llegado al final: le toca al usuario. */
    private fun endDemo() {
        runner = null
        desktopView.desktop = desktop
        trackpad.ghostFingers = emptyMap()
        flow.demoFinished()
        refreshPanel()
    }

    // ---- Controles ----

    private fun goBack() {
        stopDemo()
        flow.back()
        refreshPanel()
    }

    /** Saltar (no cuenta como hecho) o, con el gesto superado, Siguiente. */
    private fun moveOn() {
        stopDemo()
        if (flow.canNext) flow.next() else flow.skip()
        refreshPanel()
    }

    private fun select(c: Challenge) {
        stopDemo()
        flow.select(c)
        refreshPanel()
    }

    /** Lo que decide el motor con los dedos del usuario: se aplica al escritorio simulado y se mira qué retos se han superado. */
    private fun onAction(action: OutputAction) {
        val newly = desktop.onAction(action)
        desktopView.invalidate()
        refreshSteps()
        if (newly.isEmpty()) return
        newly.forEach(flow::completed)
        updateSettings { it.copy(guideChallenges = it.guideChallenges + newly) }
        trackpad.showNotice(getString(R.string.prac_done, UiText.challenge(this, newly.first())))
        refreshPanel()
    }

    // ---- Dibujo ----

    /** Los pasos que se ven ahora: los de la demo mientras dura, y si no los del escritorio del usuario. */
    private fun currentSteps(): List<StepProgress> = runner?.steps() ?: desktop.stepsOf(flow.challenge)

    /** Vuelve a dibujar la lista de pasos solo si algún paso ha cambiado de estado (se llama con cada evento del motor y cada fotograma). */
    private fun refreshSteps() {
        val now = flow.challenge to currentSteps()
        if (now == shownSteps) return
        shownSteps = now
        stepsBox.removeAllViews()
        now.second.forEachIndexed { i, progress -> stepsBox.addView(stepRow(i + 1, progress)) }
        desktopView.steps = now.second
        trackpad.templateStep = now.second.firstOrNull { it.state == StepState.CURRENT }?.step
    }

    private fun stepRow(number: Int, progress: StepProgress): View {
        val color = StepPalette.color(progress.step.color)
        val badge = TextView(this).apply {
            gravity = Gravity.CENTER
            textSize = 13f
            typeface = Typeface.DEFAULT_BOLD
            text = if (progress.state == StepState.DONE) "✓" else number.toString()
            when (progress.state) {
                StepState.CURRENT -> {
                    setTextColor(StepPalette.ON_COLOR)
                    background = GlassTheme.rounded(this@PracticeActivity, color, 11f)
                }

                StepState.DONE -> {
                    setTextColor(StepPalette.ON_COLOR)
                    background = GlassTheme.rounded(this@PracticeActivity, (color and 0x00FFFFFF) or 0xB3000000.toInt(), 11f)
                }

                StepState.PENDING -> {
                    setTextColor(color)
                    background = GlassTheme.rounded(this@PracticeActivity, Color.TRANSPARENT, 11f, color)
                }
            }
        }
        val label = GlassTheme.text(
            this, UiText.step(this, progress.step), 14f,
            if (progress.state == StepState.CURRENT) GlassTheme.TEXT else GlassTheme.TEXT_SECONDARY,
            bold = progress.state == StepState.CURRENT,
        )
        return LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(0, (3 * density).toInt(), 0, (3 * density).toInt())
            val size = (22 * density).toInt()
            addView(badge, LinearLayout.LayoutParams(size, size).apply { marginEnd = (10 * density).toInt() })
            addView(label, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        }
    }

    /** Un botón de la fila de controles: los tres del mismo ancho y sin cortarse en vertical ni en horizontal. */
    private fun controlButton(label: String, onClick: () -> Unit): Button = GlassTheme.button(this, label, onClick = onClick).apply {
        textSize = 13f
        maxLines = 1
        val h = (6 * density).toInt()
        setPadding(h, (6 * density).toInt(), h, (6 * density).toInt())
        layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply {
            topMargin = (4 * density).toInt()
            marginEnd = (6 * density).toInt()
        }
    }

    /** El aspecto de un botón de [GlassTheme.button] (relleno de acento o de cristal), para cambiarlo sin crear otro. */
    private fun styleButton(button: Button, accent: Boolean) {
        button.setTextColor(if (accent) Color.WHITE else GlassTheme.TEXT)
        button.background = GlassTheme.ripple(
            this,
            if (accent) GlassTheme.accentBackground(this, GlassTheme.RADIUS_ROW) else GlassTheme.rounded(this, GlassTheme.ELEVATED, GlassTheme.RADIUS_ROW),
            GlassTheme.RADIUS_ROW,
        )
    }

    private fun setEnabled(button: Button, enabled: Boolean) {
        button.isEnabled = enabled
        button.alpha = if (enabled) 1f else 0.4f
    }

    /** Pone el título, el estado, los pasos, la plantilla, los controles y los botones de la lista según el estado de [flow]. */
    private fun refreshPanel() {
        val c = flow.challenge
        val phase = flow.phase
        titleText.text = UiText.challengeLabel(this, c)
        statusText.text = getString(
            when (phase) {
                PracticePhase.INTRO -> if (desktop.done.isEmpty() && flow.skipped.isEmpty()) R.string.prac_status_intro_first else R.string.prac_status_intro
                PracticePhase.DEMO -> R.string.prac_status_demo
                PracticePhase.USER_TURN -> R.string.prac_status_turn
                PracticePhase.DONE -> if (flow.canNext) R.string.prac_status_done else R.string.prac_status_done_last
                PracticePhase.SKIPPED -> R.string.prac_status_skipped
            },
        )
        noteText.text = if (c == Challenge.THREE_FINGERS) getString(R.string.prac_three_note) else ""
        noteText.visibility = if (noteText.text.isEmpty()) View.GONE else View.VISIBLE
        shownSteps = null
        refreshSteps()

        // La plantilla solo se ve en el turno del usuario; la pista de «zona de ratón» se aparta mientras tanto.
        trackpad.templateChallenge = if (flow.showsTemplate) c else null
        trackpad.padHint = if (flow.showsTemplate) null else getString(R.string.prac_pad_hint)
        trackpad.acceptsTouch = flow.acceptsTouch

        setEnabled(backButton, flow.canBack)
        playButton.text = getString(if (phase == PracticePhase.INTRO || phase == PracticePhase.SKIPPED) R.string.prac_play else R.string.prac_repeat)
        if (flow.canNext) {
            moveOnButton.text = getString(R.string.prac_next)
            styleButton(moveOnButton, accent = true)
            setEnabled(moveOnButton, true)
        } else {
            moveOnButton.text = getString(R.string.prac_skip)
            styleButton(moveOnButton, accent = false)
            setEnabled(moveOnButton, flow.canSkip)
        }

        chips.removeAllViews()
        for (ch in desktop.challenges) {
            val done = ch in desktop.done
            val skipped = ch in flow.skipped
            chips.addView(TextView(this).apply {
                text = (if (done) "✓ " else "") + UiText.challengeLabel(this@PracticeActivity, ch)
                textSize = 13f
                setTextColor(if (done) GlassTheme.GREEN else if (skipped) GlassTheme.TEXT_TERTIARY else GlassTheme.TEXT)
                gravity = Gravity.CENTER
                val h = (12 * density).toInt()
                setPadding(h, (6 * density).toInt(), h, (6 * density).toInt())
                background = GlassTheme.rounded(this@PracticeActivity, GlassTheme.ELEVATED, GlassTheme.RADIUS_CHIP + 6, if (ch == c) GlassTheme.accent else 0)
                setOnClickListener { select(ch) } // tocar un gesto saltado lo vuelve a pedir
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { marginEnd = (6 * density).toInt() }
            })
        }
        if (desktop.allDone && !keepPracticing && runner == null) showCongratulations()
    }

    /** Todos los retos obligatorios superados: enhorabuena y paso al trackpad real. Se puede seguir practicando. */
    private fun showCongratulations() {
        details.visibility = View.GONE
        controls.visibility = View.GONE
        if (panel.findViewWithTag<View>(CONGRATS_TAG) != null) return
        updateSettings { it.copy(practiceDone = true) }
        val box = LinearLayout(this).apply {
            tag = CONGRATS_TAG
            orientation = LinearLayout.VERTICAL
            addView(GlassTheme.text(this@PracticeActivity, getString(R.string.prac_congrats_title), 20f, GlassTheme.GREEN, bold = true))
            addView(GlassTheme.text(this@PracticeActivity, getString(R.string.prac_congrats_text), 14f, GlassTheme.TEXT_SECONDARY))
            addView(LinearLayout(this@PracticeActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                addView(GlassTheme.button(this@PracticeActivity, getString(R.string.prac_use_trackpad), accent = true) {
                    startActivity(Intent(this@PracticeActivity, MainActivity::class.java))
                    finish()
                })
                addView(GlassTheme.button(this@PracticeActivity, getString(R.string.prac_keep_practising)) {
                    keepPracticing = true
                    panel.removeView(panel.findViewWithTag(CONGRATS_TAG))
                    details.visibility = View.VISIBLE
                    controls.visibility = View.VISIBLE
                })
            })
        }
        panel.addView(box)
    }

    /** Un ScrollView que no pasa de una altura máxima. */
    private class CappedScrollView(context: Context, private val maxHeightPx: Int) : ScrollView(context) {
        override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
            super.onMeasure(widthMeasureSpec, View.MeasureSpec.makeMeasureSpec(maxHeightPx, View.MeasureSpec.AT_MOST))
        }
    }

    private companion object {
        const val CONGRATS_TAG = "congrats"
        const val KEY_CHALLENGE = "challenge"

        /** ~60 fotogramas por segundo: la demo se calcula con el reloj, no con el número de fotogramas. */
        const val FRAME_MS = 8L
    }
}
