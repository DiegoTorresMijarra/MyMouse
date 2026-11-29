package dev.mymouse

import android.app.Activity
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.view.ViewGroup
import android.view.WindowManager
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.Toast
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import dev.mymouse.core.gesture.OutputAction
import dev.mymouse.core.gesture.TrackpadEngine
import dev.mymouse.core.guide.DemoPlayer
import dev.mymouse.core.guide.DemoScript
import dev.mymouse.core.guide.PracticeDesktop
import dev.mymouse.core.protocol.GestureListEntry
import dev.mymouse.core.protocol.Message

/**
 * El modo demo (docs/spec-v7-guia.md §3.1): la zona de práctica sin retos, a pantalla completa y con el tema elegido. Un guion fijo
 * (mover, clic, scroll, arrastrar, zoom y una forma) se reproduce solo, con los dedos dibujados, y se repite. Sirve para hacer capturas
 * y vídeos sin depender del PC: el guion inyecta toques en el `TrackpadEngine`, no hay toques reales (se ignoran). Atrás para salir.
 */
class DemoActivity : Activity() {

    private lateinit var desktopView: DesktopView
    private lateinit var trackpad: TrackpadView
    private lateinit var player: DemoPlayer
    private var shownLap = 0
    private val ui = Handler(Looper.getMainLooper())
    private val density get() = resources.displayMetrics.density
    private val step = object : Runnable {
        override fun run() {
            for (input in player.poll(SystemClock.uptimeMillis())) trackpad.inject(input)
            if (player.lap != shownLap) { // empieza otra vuelta: el escritorio, de cero
                shownLap = player.lap
                desktopView.desktop = PracticeDesktop(shapesEnabled = false)
                desktopView.invalidate()
            }
            ui.postDelayed(this, STEP_MS)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val settings = AppSettings.load(this)
        GlassTheme.refresh(this) // el tema elegido, antes de crear ninguna vista
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        WindowCompat.setDecorFitsSystemWindows(window, false)

        val shapes = ShapeStore(this)
        val withShape = settings.gestureFingers == 4 && "circle" in shapes.enabled
        val recognizer = if (withShape) shapes.recognizer(minSizePx = 40 * density) else null
        val config = settings.trackpadConfig().copy(windowsGestures = true)
        var desktop = PracticeDesktop(shapesEnabled = false)
        desktopView = DesktopView(this, desktop)
        trackpad = TrackpadView(this, TrackpadEngine(if (recognizer == null) config.copy(gestureFingers = 0) else config, recognizer)) { action: OutputAction ->
            desktopView.desktop.onAction(action)
            desktopView.invalidate()
        }.apply {
            connected = true
            showCheatSheet = false
            framed = true
            acceptsTouch = false
            shapeStore = shapes
            hostGestureList = Message.GestureList("", shapes.enabled.map { GestureListEntry(it, "", false) })
        }

        val landscape = resources.displayMetrics.widthPixels > resources.displayMetrics.heightPixels
        val m = (12 * density).toInt()
        val content = LinearLayout(this).apply {
            orientation = if (landscape) LinearLayout.HORIZONTAL else LinearLayout.VERTICAL
            setPadding(m, m, m, m)
        }
        if (landscape) {
            content.addView(desktopView, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MATCH_PARENT, 1f))
            content.addView(trackpad, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MATCH_PARENT, 1f).apply { marginStart = m })
        } else {
            content.addView(desktopView, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 0.42f))
            content.addView(trackpad, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 0.58f).apply { topMargin = m })
        }
        val root = FrameLayout(this).apply {
            background = GlassTheme.universe(this@DemoActivity)
            addView(content, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
        }
        ViewCompat.setOnApplyWindowInsetsListener(root) { v, insets ->
            val cut = insets.getInsets(WindowInsetsCompat.Type.displayCutout())
            v.setPadding(cut.left, cut.top, cut.right, cut.bottom)
            insets
        }
        setContentView(root)
        WindowInsetsControllerCompat(window, window.decorView).apply {
            hide(WindowInsetsCompat.Type.systemBars())
            systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        }
        Toast.makeText(this, getString(R.string.demo_hint), Toast.LENGTH_SHORT).show()

        // El guion se calcula con el tamaño real del trackpad, cuando ya lo tiene.
        trackpad.post {
            player = DemoPlayer(DemoScript.build(trackpad.width.toFloat(), trackpad.height.toFloat(), withShape))
            shownLap = 0
            ui.post(step)
        }
    }

    override fun onDestroy() {
        ui.removeCallbacks(step)
        super.onDestroy()
    }

    private companion object {
        const val STEP_MS = 8L
    }
}
