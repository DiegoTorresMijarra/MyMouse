package dev.mymouse

import android.app.Activity
import android.content.Intent
import android.os.Bundle
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.HorizontalScrollView
import android.widget.LinearLayout
import android.widget.TextView
import dev.mymouse.core.gesture.OutputAction
import dev.mymouse.core.gesture.TrackpadEngine
import dev.mymouse.core.guide.Challenge
import dev.mymouse.core.guide.PracticeDesktop
import dev.mymouse.core.guide.TipCenter
import dev.mymouse.core.protocol.GestureListEntry
import dev.mymouse.core.protocol.Message

/**
 * La zona de práctica (docs/spec-v7-guia.md §2.6): un escritorio simulado dentro del móvil, sin PC.
 * Arriba el monitor en miniatura ([DesktopView]); abajo el trackpad de verdad ([TrackpadView] con el mismo `TrackpadEngine`), conectado
 * a un destino falso (el [PracticeDesktop]). Qué evento supera cada reto lo decide `core`; aquí solo se dibuja.
 */
class PracticeActivity : Activity() {

    private lateinit var settings: AppSettings
    private lateinit var desktop: PracticeDesktop
    private lateinit var desktopView: DesktopView
    private lateinit var trackpad: TrackpadView
    private lateinit var howTo: HowToView
    private lateinit var hint: TextView
    private lateinit var chips: LinearLayout
    private lateinit var panel: LinearLayout
    private lateinit var screen: GlassTheme.Screen
    private var current: Challenge = Challenge.MOVE
    private var keepPracticing = false
    private val density get() = resources.displayMetrics.density

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        settings = AppSettings.load(this)
        val shapes = ShapeStore(this)
        val shapesEnabled = settings.gestureFingers == 4 && shapes.enabled.isNotEmpty()
        val saved = settings.guideChallenges
        // Si ya se completó todo, la práctica empieza de cero (lo guardado se conserva).
        val allSaved = Challenge.available(shapesEnabled).all { it in saved }
        desktop = PracticeDesktop(shapesEnabled, initiallyDone = if (allSaved) emptySet() else saved)
        current = nextPending() ?: Challenge.MOVE

        screen = GlassTheme.Screen(this, getString(R.string.prac_title), scrollable = false)
        desktopView = DesktopView(this, desktop).also { it.highlight = current }
        howTo = HowToView(this).also { it.challenge = current }
        hint = GlassTheme.text(this, "", 14f, GlassTheme.TEXT_SECONDARY)
        chips = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        panel = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            background = GlassTheme.cardDrawable(this@PracticeActivity)
            val p = (12 * density).toInt()
            setPadding(p, p, p, p)
            addView(HorizontalScrollView(this@PracticeActivity).apply { isHorizontalScrollBarEnabled = false; addView(chips) })
            addView(howTo, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = (8 * density).toInt() })
            addView(hint, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = (6 * density).toInt() })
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

        val landscape = resources.displayMetrics.widthPixels > resources.displayMetrics.heightPixels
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
            val maxDesktop = (resources.displayMetrics.heightPixels * 0.30f).toInt()
            screen.content.addView(desktopView, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, maxDesktop))
            screen.content.addView(panel, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = m })
            screen.content.addView(trackpad, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f).apply { topMargin = m })
        }
        refreshPanel()
        screen.setContentView()
    }

    private fun nextPending(): Challenge? = desktop.challenges.firstOrNull { it !in desktop.done }

    /** Lo que decide el motor: se aplica al escritorio simulado y se mira qué retos se han superado. */
    private fun onAction(action: OutputAction) {
        val newly = desktop.onAction(action)
        desktopView.invalidate()
        if (newly.isEmpty()) return
        updateSettings { it.copy(guideChallenges = it.guideChallenges + newly) }
        trackpad.showNotice(getString(R.string.prac_done, UiText.challenge(this, newly.first())))
        if (current in desktop.done) current = nextPending() ?: current
        refreshPanel()
    }

    private fun refreshPanel() {
        desktopView.highlight = current
        howTo.challenge = current
        hint.text = UiText.challengeHint(this, current)
        chips.removeAllViews()
        for (c in desktop.challenges) {
            val done = c in desktop.done
            chips.addView(TextView(this).apply {
                text = (if (done) "✓ " else "") + UiText.challenge(this@PracticeActivity, c)
                textSize = 13f
                setTextColor(if (done) GlassTheme.GREEN else GlassTheme.TEXT)
                gravity = Gravity.CENTER
                val h = (12 * density).toInt()
                setPadding(h, (6 * density).toInt(), h, (6 * density).toInt())
                background = GlassTheme.rounded(this@PracticeActivity, GlassTheme.ELEVATED, GlassTheme.RADIUS_CHIP + 6, if (c == current) GlassTheme.accent else 0)
                setOnClickListener {
                    current = c
                    refreshPanel()
                }
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { marginEnd = (6 * density).toInt() }
            })
        }
        if (desktop.allDone && !keepPracticing) showCongratulations()
    }

    /** Todos los retos superados: enhorabuena y paso al trackpad real. Se puede seguir practicando. */
    private fun showCongratulations() {
        hint.visibility = View.GONE
        howTo.visibility = View.GONE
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
                    hint.visibility = View.VISIBLE
                    howTo.visibility = View.VISIBLE
                })
            })
        }
        panel.addView(box)
    }

    private companion object {
        const val CONGRATS_TAG = "congrats"
    }
}
