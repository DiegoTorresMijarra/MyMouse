package dev.mymouse

import android.app.Activity
import android.content.Context
import android.content.Intent
import android.graphics.Color
import android.graphics.Typeface
import android.os.Bundle
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.HorizontalScrollView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import dev.mymouse.core.gesture.OutputAction
import dev.mymouse.core.gesture.TrackpadEngine
import dev.mymouse.core.guide.Challenge
import dev.mymouse.core.guide.PracticeDesktop
import dev.mymouse.core.guide.StepProgress
import dev.mymouse.core.guide.StepState
import dev.mymouse.core.guide.TipCenter
import dev.mymouse.core.protocol.GestureListEntry
import dev.mymouse.core.protocol.Message

/**
 * La zona de práctica (docs/spec-v7-guia.md §2.6): un escritorio simulado dentro del móvil, sin PC.
 * Arriba el monitor en miniatura ([DesktopView]); abajo el trackpad de verdad ([TrackpadView] con el mismo `TrackpadEngine`), conectado
 * a un destino falso (el [PracticeDesktop]). Qué evento supera cada reto lo decide `core`; aquí solo se dibuja.
 *
 * v7.3: cada reto se explica en pasos numerados, y el color de cada paso es el del elemento del escritorio al que se refiere. El reto
 * de 3 dedos es opcional (el sistema puede quedarse con esos gestos) y se puede saltar.
 */
class PracticeActivity : Activity() {

    private lateinit var settings: AppSettings
    private lateinit var desktop: PracticeDesktop
    private lateinit var desktopView: DesktopView
    private lateinit var trackpad: TrackpadView
    private lateinit var howTo: HowToView
    private lateinit var stepsBox: LinearLayout
    private lateinit var optionalBox: LinearLayout
    private lateinit var details: ScrollView
    private lateinit var chips: LinearLayout
    private lateinit var panel: LinearLayout
    private lateinit var screen: GlassTheme.Screen
    private var current: Challenge = Challenge.MOVE
    private var keepPracticing = false
    private var shownSteps: Pair<Challenge, List<StepProgress>>? = null
    private val density get() = resources.displayMetrics.density

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        settings = AppSettings.load(this)
        val shapes = ShapeStore(this)
        val shapesEnabled = settings.gestureFingers == 4 && shapes.enabled.isNotEmpty()
        val saved = settings.guideChallenges
        // Si ya se completó todo lo obligatorio, la práctica empieza de cero (lo guardado se conserva).
        val allSaved = Challenge.required(shapesEnabled).all { it in saved }
        desktop = PracticeDesktop(shapesEnabled, initiallyDone = if (allSaved) emptySet() else saved)
        current = desktop.nextPending() ?: Challenge.MOVE

        val landscape = resources.displayMetrics.widthPixels > resources.displayMetrics.heightPixels
        val screenHeight = resources.displayMetrics.heightPixels

        screen = GlassTheme.Screen(this, getString(R.string.prac_title), scrollable = false)
        desktopView = DesktopView(this, desktop)
        howTo = HowToView(this).also { it.challenge = current }
        stepsBox = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        optionalBox = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        chips = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        // Animación, pasos y aviso del reto: con tope de altura (si no, en móviles bajos se comerían el trackpad) y desplazables.
        details = CappedScrollView(this, (screenHeight * (if (landscape) 0.34f else 0.27f)).toInt()).apply {
            isVerticalScrollBarEnabled = false
            addView(LinearLayout(this@PracticeActivity).apply {
                orientation = LinearLayout.VERTICAL
                addView(howTo, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
                addView(stepsBox, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = (6 * density).toInt() })
                addView(optionalBox, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
            })
        }
        panel = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            background = GlassTheme.cardDrawable(this@PracticeActivity)
            val p = (12 * density).toInt()
            setPadding(p, p, p, p)
            addView(HorizontalScrollView(this@PracticeActivity).apply { isHorizontalScrollBarEnabled = false; addView(chips) })
            addView(details, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = (8 * density).toInt() })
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
            padHint = getString(R.string.prac_pad_hint)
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

    /** Lo que decide el motor: se aplica al escritorio simulado y se mira qué retos se han superado. */
    private fun onAction(action: OutputAction) {
        val newly = desktop.onAction(action)
        desktopView.invalidate()
        refreshSteps()
        if (newly.isEmpty()) return
        updateSettings { it.copy(guideChallenges = it.guideChallenges + newly) }
        trackpad.showNotice(getString(R.string.prac_done, UiText.challenge(this, newly.first())))
        if (current in desktop.done) current = desktop.nextPending() ?: current
        refreshPanel()
    }

    /** Vuelve a dibujar la lista de pasos solo si algún paso ha cambiado de estado (se llama con cada evento del motor). */
    private fun refreshSteps() {
        val now = current to desktop.stepsOf(current)
        if (now == shownSteps) return
        shownSteps = now
        stepsBox.removeAllViews()
        now.second.forEachIndexed { i, progress -> stepsBox.addView(stepRow(i + 1, progress)) }
        desktopView.steps = now.second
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

    /** Aviso y botón de saltar de un reto opcional (el de 3 dedos). */
    private fun refreshOptional() {
        optionalBox.removeAllViews()
        if (!current.optional) return
        if (current == Challenge.THREE_FINGERS) {
            optionalBox.addView(GlassTheme.text(this, getString(R.string.prac_three_note), 12f, GlassTheme.AMBER).apply {
                setPadding(0, (8 * density).toInt(), 0, 0)
            })
        }
        if (current in desktop.skipped) {
            optionalBox.addView(GlassTheme.note(this, getString(R.string.prac_skipped_note)))
        } else if (current !in desktop.done) {
            optionalBox.addView(GlassTheme.button(this, getString(R.string.prac_skip)) {
                desktop.skip(current)
                current = desktop.nextPending() ?: current
                refreshPanel()
            })
        }
    }

    private fun refreshPanel() {
        howTo.challenge = current
        shownSteps = null
        refreshSteps()
        refreshOptional()
        chips.removeAllViews()
        for (c in desktop.challenges) {
            val done = c in desktop.done
            val skipped = c in desktop.skipped
            chips.addView(TextView(this).apply {
                text = (if (done) "✓ " else "") + UiText.challengeLabel(this@PracticeActivity, c)
                textSize = 13f
                setTextColor(if (done) GlassTheme.GREEN else if (skipped) GlassTheme.TEXT_TERTIARY else GlassTheme.TEXT)
                gravity = Gravity.CENTER
                val h = (12 * density).toInt()
                setPadding(h, (6 * density).toInt(), h, (6 * density).toInt())
                background = GlassTheme.rounded(this@PracticeActivity, GlassTheme.ELEVATED, GlassTheme.RADIUS_CHIP + 6, if (c == current) GlassTheme.accent else 0)
                setOnClickListener {
                    desktop.unskip(c) // tocar un reto saltado lo vuelve a pedir
                    current = c
                    refreshPanel()
                }
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { marginEnd = (6 * density).toInt() }
            })
        }
        if (desktop.allDone && !keepPracticing) showCongratulations()
    }

    /** Todos los retos obligatorios superados: enhorabuena y paso al trackpad real. Se puede seguir practicando. */
    private fun showCongratulations() {
        details.visibility = View.GONE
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
    }
}
