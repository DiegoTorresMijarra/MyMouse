package dev.mymouse

import android.app.Activity
import android.content.Context
import android.content.res.Configuration
import android.content.Intent
import android.graphics.Color
import android.graphics.Typeface
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.text.TextUtils
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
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
import dev.mymouse.core.guide.PracticeLayout
import dev.mymouse.core.guide.PracticePhase
import dev.mymouse.core.guide.Prompter
import dev.mymouse.core.guide.PrompterStatus
import dev.mymouse.core.guide.StepProgress
import dev.mymouse.core.guide.StepState
import dev.mymouse.core.guide.TipCenter
import dev.mymouse.core.protocol.GestureListEntry
import dev.mymouse.core.protocol.Message

/**
 * «¿Cómo funciona MyMouse?» (docs/spec-v7-guia.md §2.6, §2.8 y §3.8): un escritorio simulado dentro del móvil, sin PC.
 * La pantalla se reparte (v7.7) dando al monitor lo justo para su aspecto y el resto al trackpad ([PracticeLayout]): el monitor en miniatura ([DesktopView]) y el trackpad de verdad ([TrackpadView] con el mismo
 * `TrackpadEngine`), conectado a un destino falso (el [PracticeDesktop]). Qué evento supera cada gesto lo decide `core`; aquí solo se dibuja.
 *
 * v7.4: cada gesto tiene una demo (Play): dedos fantasma sobre el trackpad y su efecto en un escritorio de mentira ([DemoRunner]); al
 * acabar le toca al usuario, con la plantilla del gesto sobre el trackpad. El orden lo lleva [PracticeFlow]. El reto de 3 dedos sigue
 * siendo opcional y lleva su aviso.
 *
 * v7.5: los controles (Atrás, Play/Repetir, Saltar/Siguiente) son tres iconos pequeños arriba a la derecha del trackpad; el texto
 * (estado y pasos) es un prompter abajo del trackpad (qué enseña lo decide [Prompter]); y la lista de gestos es una bandeja que se
 * despliega sobre el escritorio desde el botón «+ gesto» (v7.6: dentro del trackpad, arriba a la izquierda, con los iconos a la derecha).
 */
class PracticeActivity : Activity() {

    private lateinit var settings: AppSettings
    private lateinit var desktop: PracticeDesktop
    private lateinit var flow: PracticeFlow
    private lateinit var desktopView: DesktopView
    private lateinit var trackpad: TrackpadView
    private lateinit var topFrame: FrameLayout
    private lateinit var padFrame: FrameLayout
    private lateinit var prompter: LinearLayout
    private lateinit var promptStatus: TextView
    private lateinit var stepsBox: LinearLayout
    private lateinit var noteText: TextView
    private lateinit var chipText: TextView
    private lateinit var chipHit: View
    private lateinit var chipHint: TextView
    private lateinit var split: SplitLayout
    private lateinit var tray: ScrollView
    private lateinit var trayGrid: FlowLayout
    private lateinit var scrim: View
    private lateinit var backButton: GlassTheme.IconButton
    private lateinit var playButton: GlassTheme.IconButton
    private lateinit var moveOnButton: GlassTheme.IconButton
    private lateinit var screen: GlassTheme.Screen
    private var congrats: View? = null
    private var keepPracticing = false
    private var shownSteps: Pair<Challenge, List<StepProgress>>? = null
    private var shownFocus = -1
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
        keepPracticing = savedInstanceState?.getBoolean(KEY_KEEP_PRACTISING) ?: false

        val landscape = resources.displayMetrics.widthPixels > resources.displayMetrics.heightPixels

        screen = GlassTheme.Screen(this, getString(R.string.prac_title), scrollable = false)
        desktopView = DesktopView(this, desktop)

        val engineConfig = settings.trackpadConfig().copy(windowsGestures = true) // los retos de 3 dedos se tienen que poder superar
        val recognizer = if (shapesEnabled) shapes.recognizer(minSizePx = 40 * density) else null
        trackpad = TrackpadView(this, TrackpadEngine(if (recognizer == null) engineConfig.copy(gestureFingers = 0) else engineConfig, recognizer), ::onAction).apply {
            connected = true
            showCheatSheet = false
            framed = true
            showStatusDot = false // esa esquina es de los controles
            shapeStore = shapes
            hostGestureList = Message.GestureList("", shapes.enabled.map { GestureListEntry(it, "", false) })
            tipCenter = TipCenter(settings.tipsShown, settings.showTips)
            inPractice = true
            insetTop = (CONTROLS_DP * density).toInt()
            onTipShown = { tip -> updateSettings { it.copy(tipsShown = it.tipsShown + tip) } }
            onTouching = { touching ->
                prompter.animate().alpha(if (touching) PROMPTER_TOUCH_ALPHA else 1f).setDuration(120).start() // el prompter se aparta mientras se toca
                if (touching && tray.visibility == View.VISIBLE) closeTray()
            }
        }

        buildTopFrame()
        buildPadFrame()

        // v7.7: el escritorio mide lo que pide su aspecto y el trackpad se queda el resto (PracticeLayout, con topes).
        split = SplitLayout(this, landscape, (8 * density).toInt(), density)
        split.addView(topFrame)
        split.addView(padFrame)
        screen.content.addView(split, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
        refreshPanel()
        screen.setContentView()
        if (savedInstanceState?.getBoolean(KEY_TRAY) == true) openTray()
    }

    /** La mitad del escritorio: el monitor simulado, y encima la enhorabuena (al acabar). */
    private fun buildTopFrame() {
        topFrame = FrameLayout(this)
        topFrame.addView(desktopView, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
    }

    /** La mitad del trackpad: el trackpad, el prompter abajo y los tres iconos arriba a la derecha. */
    private fun buildPadFrame() {
        promptStatus = GlassTheme.text(this, "", 13f, GlassTheme.TEXT_SECONDARY).apply {
            maxLines = 2
            ellipsize = TextUtils.TruncateAt.END
        }
        stepsBox = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        noteText = GlassTheme.text(this, "", 12f, GlassTheme.AMBER).apply {
            maxLines = 3
            ellipsize = TextUtils.TruncateAt.END
            setPadding(0, (4 * density).toInt(), 0, 0)
        }
        // No es clicable: los toques lo atraviesan y llegan al trackpad.
        prompter = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            val p = (10 * density).toInt()
            setPadding(p, (8 * density).toInt(), p, (6 * density).toInt())
            background = GlassTheme.rounded(this@PracticeActivity, (GlassTheme.panelSolid and 0x00FFFFFF) or 0xE6000000.toInt(), GlassTheme.RADIUS_CARD, GlassTheme.BORDER)
            isClickable = false
            clipChildren = true
            addView(promptStatus)
            addView(stepsBox, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = (4 * density).toInt() })
            addView(noteText)
        }

        // El telón recoge los toques fuera de la bandeja y la pliega (y no deja pasar nada al motor del trackpad).
        scrim = View(this).apply {
            visibility = View.GONE
            setBackgroundColor(0x66000000)
            setOnClickListener { closeTray() }
        }
        trayGrid = FlowLayout(this, 0)
        tray = object : ScrollView(this) {
            // La bandeja no pasa de ~70 % del trackpad: si hay muchos gestos, se desplaza.
            override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
                val cap = (MeasureSpec.getSize(heightMeasureSpec) * 0.7f).toInt()
                super.onMeasure(widthMeasureSpec, MeasureSpec.makeMeasureSpec(cap, MeasureSpec.AT_MOST))
            }
        }.apply {
            visibility = View.GONE
            isVerticalScrollBarEnabled = false
            isClickable = true // consume los toques: no llegan al trackpad
            val p = (7 * density).toInt()
            setPadding(p, p, p, p)
            clipToPadding = false
            background = GlassTheme.rounded(this@PracticeActivity, GlassTheme.panelSolid or 0xFF000000.toInt(), GlassTheme.RADIUS_CARD, GlassTheme.BORDER)
            addView(trayGrid)
        }
        buildChip()
        buildChipHint()

        backButton = controlIcon(GlassTheme.IconButton.Kind.BACK, R.string.prac_back) { goBack() }
        playButton = controlIcon(GlassTheme.IconButton.Kind.PLAY, R.string.prac_play) { playDemo() }
        moveOnButton = controlIcon(GlassTheme.IconButton.Kind.NEXT, R.string.prac_skip) { moveOn() }
        // La fila de controles consume sus toques: nada de lo que se pulse aquí llega al motor del trackpad.
        val controls = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            isClickable = true
            addView(backButton)
            addView(playButton)
            addView(moveOnButton)
        }

        padFrame = FrameLayout(this)
        padFrame.addView(trackpad, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
        val pm = (8 * density).toInt()
        padFrame.addView(prompter, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.BOTTOM).apply { setMargins(pm, pm, pm, pm) })
        // Franja superior: el chip «+ gesto» a la izquierda (con elipsis si el nombre es largo) y los iconos a la derecha.
        val strip = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            val side = (4 * density).toInt()
            setPadding(side, 0, side, 0)
            addView(chipHit, LinearLayout.LayoutParams(0, (CONTROL_DP * density).toInt(), 1f))
            addView(controls, LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        }
        // La bandeja se despliega dentro del trackpad, hacia abajo desde la franja.
        padFrame.addView(scrim, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
        val tm = (6 * density).toInt()
        padFrame.addView(tray, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.TOP).apply {
            setMargins(tm, (CONTROL_DP * density).toInt(), tm, tm)
        })
        padFrame.addView(chipHint, FrameLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.TOP or Gravity.START).apply {
            setMargins((14 * density).toInt(), (CONTROL_DP * density).toInt() - (4 * density).toInt(), 0, 0)
        })
        padFrame.addView(strip, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.TOP)) // encima del telón: el chip sigue pulsable

        // Alto fijo del prompter (así la plantilla y la demo no se mueven cuando cambia el texto): una parte del trackpad, con tope.
        padFrame.addOnLayoutChangeListener { _, l, t, r, b, ol, ot, orr, ob ->
            if (b - t == ob - ot && r - l == orr - ol) return@addOnLayoutChangeListener
            val h = b - t
            val wanted = (h * 0.42f).coerceIn(minOf(92 * density, h * 0.5f), 132 * density).toInt()
            val lp = prompter.layoutParams as FrameLayout.LayoutParams
            if (lp.height != wanted) {
                lp.height = wanted
                prompter.layoutParams = lp
            }
            trackpad.insetBottom = wanted + pm * 2
        }
    }

    /** «Toca para ver más gestos», bajo el chip. No es clicable: los toques pasan al trackpad. */
    private fun buildChipHint() {
        chipHint = GlassTheme.text(this, getString(R.string.prac_pick_hint), 11f, GlassTheme.TEXT_TERTIARY).apply {
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.END
        }
    }

    /** El chip «+ gesto en curso» de la franja del trackpad: compacto, a juego con los iconos. Despliega la bandeja. */
    private fun buildChip() {
        chipText = GlassTheme.text(this, "", 12f, GlassTheme.TEXT, bold = true).apply {
            gravity = Gravity.CENTER
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.END
            maxWidth = (170 * density).toInt()
            val h = (10 * density).toInt()
            setPadding(h, 0, h, 0)
            background = GlassTheme.rounded(this@PracticeActivity, GlassTheme.ELEVATED, GlassTheme.RADIUS_CHIP + 12, GlassTheme.accent)
        }
        // El objetivo mide 40 dp de alto (la píldora, 26) y consume sus toques: no llegan al motor del trackpad.
        val hit = FrameLayout(this).apply {
            isClickable = true
            isFocusable = true
            contentDescription = getString(R.string.prac_pick_gesture)
            tooltipText = getString(R.string.prac_pick_gesture)
            setOnClickListener { if (tray.visibility == View.VISIBLE) closeTray() else openTray() }
            val v = (7 * density).toInt()
            setPadding(0, v, (6 * density).toInt(), v)
            addView(chipText, FrameLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, (26 * density).toInt(), Gravity.CENTER_VERTICAL))
        }
        // Un contenedor que ocupa el hueco y deja el chip pegado a la izquierda: los toques fuera del chip pasan al trackpad.
        chipHit = FrameLayout(this).apply {
            addView(hit, FrameLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.MATCH_PARENT, Gravity.START or Gravity.CENTER_VERTICAL))
        }
    }

    /** Un icono de 40 dp (círculo de 26, glifo de 15) con su nombre al mantenerlo pulsado. */
    private fun controlIcon(kind: GlassTheme.IconButton.Kind, nameRes: Int, onClick: () -> Unit) =
        GlassTheme.IconButton(this, kind, sizeDp = ICON_DP, insetDp = 7f, glyphScale = 0.58f).apply {
            setName(getString(nameRes))
            setOnClickListener { onClick() }
        }

    private fun GlassTheme.IconButton.setName(name: String) {
        contentDescription = name
        tooltipText = name
    }

    /** Al girar el móvil no se recrea la pantalla (se perdería el avance): solo se recoloca el reparto y se corta la demo, que iba a medida. */
    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        stopDemo()
        split.horizontal = newConfig.orientation == Configuration.ORIENTATION_LANDSCAPE
        split.requestLayout()
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        outState.putString(KEY_CHALLENGE, flow.challenge.id)
        outState.putBoolean(KEY_KEEP_PRACTISING, keepPracticing)
        outState.putBoolean(KEY_TRAY, tray.visibility == View.VISIBLE)
    }

    override fun onPause() {
        stopDemo()
        super.onPause()
    }

    override fun onDestroy() {
        ui.removeCallbacks(demoFrame)
        super.onDestroy()
    }

    @Deprecated("Deprecated in Java")
    override fun onBackPressed() {
        if (tray.visibility == View.VISIBLE) closeTray() else super.onBackPressed()
    }

    // ---- Bandeja de gestos ----

    private fun openTray() {
        rebuildTray()
        scrim.visibility = View.VISIBLE
        tray.visibility = View.VISIBLE
        chipHint.visibility = View.INVISIBLE
    }

    private fun closeTray() {
        scrim.visibility = View.GONE
        tray.visibility = View.GONE
        chipHint.visibility = View.VISIBLE
    }

    /** La rejilla de gestos con su estado: hecho (✓), saltado u opcional; el actual lleva el borde del acento. */
    private fun rebuildTray() {
        trayGrid.removeAllViews()
        for (ch in desktop.challenges) {
            val done = ch in desktop.done
            val skipped = ch in flow.skipped
            val label = UiText.challengeLabel(this, ch)
            // v7.7: la misma píldora que el chip «+ gesto» (26 dp, 12 sp en negrita, 10 dp de relleno, radio 18); el padding invisible
            // del contenedor amplía el objetivo táctil (~38 dp de alto) sin agrandarla.
            val pill = TextView(this).apply {
                text = when {
                    done -> "✓ $label"
                    skipped && !ch.optional -> getString(R.string.prac_chip_skipped, label)
                    else -> label
                }
                textSize = 12f
                setTypeface(typeface, Typeface.BOLD)
                maxLines = 1
                ellipsize = TextUtils.TruncateAt.END
                setTextColor(if (done) GlassTheme.GREEN else if (skipped || ch.optional) GlassTheme.TEXT_TERTIARY else GlassTheme.TEXT)
                gravity = Gravity.CENTER
                val h = (10 * density).toInt()
                setPadding(h, 0, h, 0)
                background = GlassTheme.ripple(
                    this@PracticeActivity,
                    GlassTheme.rounded(this@PracticeActivity, GlassTheme.ELEVATED, GlassTheme.RADIUS_CHIP + 12, if (ch == flow.challenge) GlassTheme.accent else 0),
                    GlassTheme.RADIUS_CHIP + 12,
                )
            }
            trayGrid.addView(FrameLayout(this).apply {
                setPadding((3 * density).toInt(), (6 * density).toInt(), (3 * density).toInt(), (6 * density).toInt())
                isClickable = true
                setOnClickListener { select(ch) } // tocar un gesto saltado lo vuelve a pedir
                addView(pill, FrameLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, (26 * density).toInt()))
            })
        }
    }

    // ---- Demo ----

    private fun playDemo() {
        if (trackpad.width == 0 || trackpad.height == 0) return
        stopDemo()
        trackpad.cancelTouches() // lo que el usuario dejara a medias no se mezcla con la demo
        flow.play()
        // La demo se ajusta al hueco libre del trackpad (sin los controles ni el prompter).
        val demo = GestureDemos.build(flow.challenge, trackpad.width.toFloat(), trackpad.freeHeight.toFloat())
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
        closeTray()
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

    /** Vuelve a dibujar el prompter solo si algún paso ha cambiado de estado (se llama con cada evento del motor y cada fotograma). */
    private fun refreshSteps() {
        val now = flow.challenge to currentSteps()
        if (now == shownSteps) return
        shownSteps = now
        desktopView.steps = now.second
        trackpad.templateStep = now.second.firstOrNull { it.state == StepState.CURRENT }?.step
        refreshPrompter(now.second)
    }

    /** El prompter: la frase de estado, el paso en curso y el siguiente (atenuado), y el aviso de 3 dedos. Si cambia el paso, entra deslizándose. */
    private fun refreshPrompter(steps: List<StepProgress>) {
        val content = Prompter.content(
            phase = flow.phase,
            challenge = flow.challenge,
            steps = steps,
            firstTime = desktop.done.isEmpty() && flow.skipped.isEmpty(),
            canNext = flow.canNext,
        )
        promptStatus.text = getString(
            when (content.status) {
                PrompterStatus.INTRO_FIRST -> R.string.prac_status_intro_first
                PrompterStatus.INTRO -> R.string.prac_status_intro
                PrompterStatus.DEMO -> R.string.prac_status_demo
                PrompterStatus.USER_TURN -> R.string.prac_status_turn
                PrompterStatus.DONE -> R.string.prac_status_done
                PrompterStatus.DONE_LAST -> R.string.prac_status_done_last
                PrompterStatus.SKIPPED -> R.string.prac_status_skipped
            },
        )
        // Con el aviso de 3 dedos no cabe el paso siguiente.
        val rows = if (content.showNote) content.steps.take(1) else content.steps
        stepsBox.removeAllViews()
        rows.forEachIndexed { i, s ->
            stepsBox.addView(stepRow(s.number, s.progress).apply { if (s.progress.state != StepState.CURRENT && i > 0) alpha = NEXT_STEP_ALPHA })
        }
        stepsBox.visibility = if (rows.isEmpty()) View.GONE else View.VISIBLE
        noteText.text = if (content.showNote) getString(R.string.prac_three_note_short) else ""
        noteText.visibility = if (content.showNote) View.VISIBLE else View.GONE
        val focus = rows.firstOrNull()?.number ?: -1
        if (focus != shownFocus && shownFocus != -1 && rows.isNotEmpty()) {
            stepsBox.translationY = 14 * density
            stepsBox.animate().translationY(0f).setDuration(180).start()
        }
        shownFocus = focus
    }

    private fun stepRow(number: Int, progress: StepProgress): View {
        val color = StepPalette.color(progress.step.color)
        val badge = TextView(this).apply {
            gravity = Gravity.CENTER
            textSize = 12f
            typeface = Typeface.DEFAULT_BOLD
            text = if (progress.state == StepState.DONE) "✓" else number.toString()
            when (progress.state) {
                StepState.CURRENT -> {
                    setTextColor(StepPalette.ON_COLOR)
                    background = GlassTheme.rounded(this@PracticeActivity, color, 10f)
                }

                StepState.DONE -> {
                    setTextColor(StepPalette.ON_COLOR)
                    background = GlassTheme.rounded(this@PracticeActivity, (color and 0x00FFFFFF) or 0xB3000000.toInt(), 10f)
                }

                StepState.PENDING -> {
                    setTextColor(color)
                    background = GlassTheme.rounded(this@PracticeActivity, Color.TRANSPARENT, 10f, color)
                }
            }
        }
        val label = GlassTheme.text(
            this, UiText.step(this, progress.step), 14f,
            if (progress.state == StepState.CURRENT) GlassTheme.TEXT else GlassTheme.TEXT_SECONDARY,
            bold = progress.state == StepState.CURRENT,
        ).apply {
            maxLines = 2
            ellipsize = TextUtils.TruncateAt.END
        }
        return LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(0, (2 * density).toInt(), 0, (2 * density).toInt())
            val size = (20 * density).toInt()
            addView(badge, LinearLayout.LayoutParams(size, size).apply { marginEnd = (8 * density).toInt() })
            addView(label, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        }
    }

    private fun setEnabled(button: View, enabled: Boolean) {
        button.isEnabled = enabled
        button.alpha = if (enabled) 1f else 0.4f
    }

    /** Pone el nombre del gesto, la plantilla, los iconos y el prompter según el estado de [flow]. */
    private fun refreshPanel() {
        val c = flow.challenge
        val phase = flow.phase
        chipText.text = "+ " + UiText.challenge(this, c)
        shownSteps = null
        refreshSteps()

        // La plantilla solo se ve en el turno del usuario; la pista de «zona de ratón» se aparta mientras tanto.
        trackpad.templateChallenge = if (flow.showsTemplate) c else null
        trackpad.padHint = if (flow.showsTemplate) null else getString(R.string.prac_pad_hint)
        trackpad.acceptsTouch = flow.acceptsTouch

        setEnabled(backButton, flow.canBack)
        val again = !(phase == PracticePhase.INTRO || phase == PracticePhase.SKIPPED)
        playButton.kind = if (again) GlassTheme.IconButton.Kind.REPEAT else GlassTheme.IconButton.Kind.PLAY
        playButton.setName(getString(if (again) R.string.prac_repeat else R.string.prac_play))
        if (flow.canNext) {
            moveOnButton.setName(getString(R.string.prac_next))
            moveOnButton.highlight = true
            setEnabled(moveOnButton, true)
        } else {
            moveOnButton.setName(getString(R.string.prac_skip))
            moveOnButton.highlight = false
            setEnabled(moveOnButton, flow.canSkip)
        }

        if (tray.visibility == View.VISIBLE) rebuildTray()
        if (desktop.allDone && !keepPracticing && runner == null) showCongratulations()
    }

    /** Todos los retos obligatorios superados: enhorabuena (sobre el escritorio) y paso al trackpad real. Se puede seguir practicando. */
    private fun showCongratulations() {
        if (congrats != null) return
        updateSettings { it.copy(practiceDone = true) }
        val box = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            background = GlassTheme.rounded(this@PracticeActivity, GlassTheme.panelSolid or 0xFF000000.toInt(), GlassTheme.RADIUS_CARD, GlassTheme.BORDER)
            val p = (10 * density).toInt() // compacta (v7.7): la tarjeta del escritorio ya no ocupa media pantalla
            setPadding(p, p, p, p)
            isClickable = true // no deja pasar toques al escritorio
            addView(GlassTheme.text(this@PracticeActivity, getString(R.string.prac_congrats_title), 17f, GlassTheme.GREEN, bold = true))
            addView(GlassTheme.text(this@PracticeActivity, getString(R.string.prac_congrats_text), 12f, GlassTheme.TEXT_SECONDARY))
            addView(LinearLayout(this@PracticeActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                addView(GlassTheme.button(this@PracticeActivity, getString(R.string.prac_use_trackpad), accent = true) {
                    startActivity(Intent(this@PracticeActivity, MainActivity::class.java))
                    finish()
                })
                addView(GlassTheme.button(this@PracticeActivity, getString(R.string.prac_keep_practising)) {
                    keepPracticing = true
                    topFrame.removeView(congrats)
                    congrats = null
                })
            })
        }
        val wrapper = ScrollView(this).apply { addView(box) }
        congrats = wrapper
        val m = (6 * density).toInt()
        topFrame.addView(wrapper, 1,FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.CENTER).apply { setMargins(m, m, m, m) })
    }

    /**
     * Reparte el espacio entre la tarjeta del escritorio (primer hijo) y el trackpad (segundo): al escritorio, lo justo para su
     * aspecto (alto en vertical, ancho en horizontal); al trackpad, todo lo demás ([PracticeLayout]).
     */
    private class SplitLayout(context: Context, var horizontal: Boolean, private val gap: Int, private val density: Float) : ViewGroup(context) {
        private var desktopPx = 0

        override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
            val w = MeasureSpec.getSize(widthMeasureSpec)
            val h = MeasureSpec.getSize(heightMeasureSpec)
            val frame = PracticeLayout.FRAME_DP
            val minDesk = PracticeLayout.MIN_DESKTOP_DP
            val minPad = PracticeLayout.MIN_PAD_DP
            val g = gap / density
            val top = getChildAt(0)
            val pad = getChildAt(1)
            if (horizontal) {
                desktopPx = (PracticeLayout.desktopWidth(w / density, h / density, g, frame, minDesk, minPad) * density).toInt()
                top.measure(MeasureSpec.makeMeasureSpec(desktopPx, MeasureSpec.EXACTLY), MeasureSpec.makeMeasureSpec(h, MeasureSpec.EXACTLY))
                pad.measure(MeasureSpec.makeMeasureSpec((w - desktopPx - gap).coerceAtLeast(0), MeasureSpec.EXACTLY), MeasureSpec.makeMeasureSpec(h, MeasureSpec.EXACTLY))
            } else {
                desktopPx = (PracticeLayout.desktopHeight(h / density, w / density, g, frame, minDesk, minPad) * density).toInt()
                top.measure(MeasureSpec.makeMeasureSpec(w, MeasureSpec.EXACTLY), MeasureSpec.makeMeasureSpec(desktopPx, MeasureSpec.EXACTLY))
                pad.measure(MeasureSpec.makeMeasureSpec(w, MeasureSpec.EXACTLY), MeasureSpec.makeMeasureSpec((h - desktopPx - gap).coerceAtLeast(0), MeasureSpec.EXACTLY))
            }
            setMeasuredDimension(w, h)
        }

        override fun onLayout(changed: Boolean, l: Int, t: Int, r: Int, b: Int) {
            val top = getChildAt(0)
            val pad = getChildAt(1)
            if (horizontal) {
                top.layout(0, 0, top.measuredWidth, top.measuredHeight)
                pad.layout(top.measuredWidth + gap, 0, top.measuredWidth + gap + pad.measuredWidth, pad.measuredHeight)
            } else {
                top.layout(0, 0, top.measuredWidth, top.measuredHeight)
                pad.layout(0, top.measuredHeight + gap, pad.measuredWidth, top.measuredHeight + gap + pad.measuredHeight)
            }
        }
    }

    /** Pone los hijos en filas que se parten cuando no caben: la rejilla de gestos de la bandeja. */
    private class FlowLayout(context: Context, private val gap: Int) : ViewGroup(context) {
        override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
            val maxW = MeasureSpec.getSize(widthMeasureSpec)
            var x = 0
            var y = 0
            var rowH = 0
            for (i in 0 until childCount) {
                val child = getChildAt(i)
                child.measure(MeasureSpec.makeMeasureSpec(maxW, MeasureSpec.AT_MOST), MeasureSpec.UNSPECIFIED)
                if (x > 0 && x + child.measuredWidth > maxW) {
                    x = 0
                    y += rowH + gap
                    rowH = 0
                }
                x += child.measuredWidth + gap
                rowH = maxOf(rowH, child.measuredHeight)
            }
            setMeasuredDimension(maxW, y + rowH)
        }

        override fun onLayout(changed: Boolean, l: Int, t: Int, r: Int, b: Int) {
            val maxW = r - l
            var x = 0
            var y = 0
            var rowH = 0
            for (i in 0 until childCount) {
                val child = getChildAt(i)
                if (x > 0 && x + child.measuredWidth > maxW) {
                    x = 0
                    y += rowH + gap
                    rowH = 0
                }
                child.layout(x, y, x + child.measuredWidth, y + child.measuredHeight)
                x += child.measuredWidth + gap
                rowH = maxOf(rowH, child.measuredHeight)
            }
        }
    }

    private companion object {
        const val KEY_CHALLENGE = "challenge"
        const val KEY_KEEP_PRACTISING = "keep_practising"
        const val KEY_TRAY = "tray_open"

        /** Lado de cada icono de control (el círculo se dibuja de 26 dp; el resto es objetivo táctil invisible). */
        const val ICON_DP = 40f

        /** Alto de la franja de arriba (chip e iconos). */
        const val CONTROL_DP = 40f

        /** Alto de la banda que reserva el trackpad arriba. */
        const val CONTROLS_DP = 52

        const val PROMPTER_TOUCH_ALPHA = 0.25f
        const val NEXT_STEP_ALPHA = 0.5f

        /** ~60 fotogramas por segundo: la demo se calcula con el reloj, no con el número de fotogramas. */
        const val FRAME_MS = 8L
    }
}
