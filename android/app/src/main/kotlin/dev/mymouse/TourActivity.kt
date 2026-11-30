package dev.mymouse

import android.app.Activity
import android.content.Intent
import android.os.Bundle
import android.view.Gravity
import android.view.MotionEvent
import android.view.ViewGroup
import android.widget.LinearLayout
import androidx.annotation.StringRes

/** Cambia los ajustes guardados sin pisar lo que haya cambiado otra pantalla: se vuelve a leer, se modifica y se guarda. */
fun Activity.updateSettings(change: (AppSettings) -> AppSettings) = change(AppSettings.load(this)).save(this)

/**
 * La bienvenida (docs/spec-v7-guia.md §2.1): de 3 a 4 pantallas que se pasan deslizando, con una ilustración y una frase cada una.
 * Se abre sola la primera vez y se repite desde Ajustes → Guía. "Saltar" la cierra y la última pantalla lleva a elegir cómo conectar.
 */
class TourActivity : Activity() {

    private class Page(val art: Art, @StringRes val title: Int, @StringRes val text: Int)

    private val pages = listOf(
        Page(Art.PHONE_PC, R.string.tour_1_title, R.string.tour_1_text),
        Page(Art.GESTURES, R.string.tour_2_title, R.string.tour_2_text),
        Page(Art.SHAPES_WIDGETS, R.string.tour_3_title, R.string.tour_3_text),
        Page(Art.WINDOWS_BLUETOOTH, R.string.tour_4_title, R.string.tour_4_text),
    )
    private var index = 0
    private lateinit var screen: GlassTheme.Screen
    private val density get() = resources.displayMetrics.density
    private var downX = 0f
    private var downY = 0f

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        index = savedInstanceState?.getInt(KEY_PAGE) ?: 0
        // Abrirla ya cuenta como vista: si se cierra la app a medias, no vuelve a salir sola.
        updateSettings { it.copy(guideSeen = true) }
        show()
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        outState.putInt(KEY_PAGE, index)
    }

    private fun show() {
        screen = GlassTheme.Screen(this, getString(R.string.tour_title))
        val page = pages[index]
        val card = screen.card(null)
        card.addView(ArtView(this, page.art), LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        card.addView(GlassTheme.text(this, getString(page.title), 22f, bold = true).apply { setPadding(0, (12 * density).toInt(), 0, (4 * density).toInt()) })
        card.addView(GlassTheme.text(this, getString(page.text), 16f, GlassTheme.TEXT_SECONDARY))
        card.addView(dots())
        // Los mismos botones y en el mismo sitio en todas las páginas (v7.3): la acción principal a todo el ancho, en su propia fila
        // (así su texto, largo en algunos idiomas, nunca se parte ni se corta), y debajo "Atrás" y "Saltar" a partes iguales.
        // En la primera página "Atrás" se oculta pero conserva su hueco, para que "Saltar" no cambie de sitio.
        val last = index == pages.lastIndex
        val gap = (8 * density).toInt()
        card.addView(GlassTheme.button(this, getString(if (last) R.string.tour_choose_connection else R.string.guide_next), accent = true) {
            if (last) {
                startActivity(Intent(this, ConnectActivity::class.java))
                finish()
            } else {
                go(1)
            }
        }.apply {
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = gap }
        })
        val secondary = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        secondary.addView(GlassTheme.button(this, getString(R.string.guide_back)) { go(-1) }.apply {
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { topMargin = gap; marginEnd = gap }
            if (index == 0) visibility = android.view.View.INVISIBLE
        })
        secondary.addView(GlassTheme.button(this, getString(R.string.guide_skip)) { finish() }.apply {
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { topMargin = gap }
        })
        card.addView(secondary)
        screen.setContentView()
    }

    private fun dots(): LinearLayout = LinearLayout(this).apply {
        gravity = Gravity.CENTER
        setPadding(0, (16 * density).toInt(), 0, (4 * density).toInt())
        for (i in pages.indices) {
            addView(android.view.View(this@TourActivity).apply {
                background = GlassTheme.rounded(this@TourActivity, if (i == index) GlassTheme.accent else GlassTheme.BORDER, 4f)
            }, LinearLayout.LayoutParams((8 * density).toInt(), (8 * density).toInt()).apply { marginStart = (4 * density).toInt(); marginEnd = (4 * density).toInt() })
        }
    }

    private fun go(delta: Int) {
        val next = (index + delta).coerceIn(0, pages.lastIndex)
        if (next == index) return
        index = next
        show()
    }

    /** Deslizar a un lado y a otro cambia de pantalla. */
    override fun dispatchTouchEvent(ev: MotionEvent): Boolean {
        when (ev.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                downX = ev.x
                downY = ev.y
            }

            MotionEvent.ACTION_UP -> {
                val dx = ev.x - downX
                val dy = ev.y - downY
                if (Math.abs(dx) > 80 * density && Math.abs(dx) > 2 * Math.abs(dy)) {
                    go(if (dx < 0) 1 else -1)
                    return true
                }
            }
        }
        return super.dispatchTouchEvent(ev)
    }

    private companion object {
        const val KEY_PAGE = "page"
    }
}
