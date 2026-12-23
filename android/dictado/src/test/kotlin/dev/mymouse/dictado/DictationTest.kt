package dev.mymouse.dictado

import android.Manifest
import android.os.Bundle
import android.os.Looper
import android.speech.SpeechRecognizer
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.TextView
import java.time.Duration
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowSpeechRecognizer

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class DictationTest {
    private val context = RuntimeEnvironment.getApplication()
    private fun result(text: String) =
        Bundle().apply { putStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION, arrayListOf(text)) }

    private fun idle() = shadowOf(Looper.getMainLooper()).idle()
    private fun recognizer() = shadowOf(ShadowSpeechRecognizer.getLatestSpeechRecognizer())

    private fun started(ended: () -> Unit = {}): DictationRun {
        ShadowSpeechRecognizer.setIsOnDeviceRecognitionAvailable(true)
        return DictationRun(context, false, { _, _ -> }, { ended() }).also { it.start(); idle() }
    }

    @Test fun vuelveAEscucharTrasCadaFrase() {
        var ended = 0
        val run = started { ended++ }
        recognizer().triggerOnResults(result("hola"))
        idle()
        recognizer().triggerOnError(SpeechRecognizer.ERROR_NO_MATCH)
        idle()
        recognizer().triggerOnResults(result("mundo"))
        idle()
        assertEquals("hola mundo", run.text)
        assertEquals(3, run.restarts)
        assertEquals(0, ended)
        run.abort()
        assertEquals(1, ended)
    }

    @Test fun alTerminarConservaLaFraseAMedias() {
        var ended = 0
        val run = started { ended++ }
        recognizer().triggerOnPartialResults(result("a medias"))
        run.stop()
        assertEquals(0, ended)
        shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(DictationRun.LAST_PHRASE_MS))
        assertEquals("a medias", run.text)
        assertEquals(1, ended)
    }

    @Test fun faltaElIdiomaYTermina() {
        var ended = 0
        val run = started { ended++ }
        recognizer().triggerOnError(SpeechRecognizer.ERROR_LANGUAGE_UNAVAILABLE)
        assertEquals(1, ended)
        assertEquals(listOf("idioma sin descargar (13)"), run.errors)
    }

    private fun views(v: View): List<View> = listOf(v) + ((v as? ViewGroup)?.let { g -> (0 until g.childCount).flatMap { views(g.getChildAt(it)) } } ?: emptyList())
    private fun MainActivity.button(label: String) = views(window.decorView).filterIsInstance<Button>().first { it.text.toString() == label }
    private fun MainActivity.shows(text: String) = views(window.decorView).filterIsInstance<TextView>().any { text in it.text }

    @Test fun laPantallaHaceUnaPruebaEntera() {
        ShadowSpeechRecognizer.setIsOnDeviceRecognitionAvailable(true)
        shadowOf(context).grantPermissions(Manifest.permission.RECORD_AUDIO)
        val activity = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        activity.button(MainActivity.LABEL_A).performClick()
        idle()
        MainActivity.PASSAGE.forEach { recognizer().triggerOnResults(result(it)); idle() }
        activity.button("Terminar").performClick()
        shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(DictationRun.LAST_PHRASE_MS))
        val total = MainActivity.PASSAGE.sumOf { Compare.words(it).size }
        assertTrue(activity.shows("$total de $total bien, 0 cambiadas, 0 perdidas"))
        assertTrue(activity.button("Compartir el informe").isShown)
    }

    @Test fun sinReconocimientoEnElMovilNoSePuedeEmpezar() {
        ShadowSpeechRecognizer.setIsOnDeviceRecognitionAvailable(false)
        val activity = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        assertFalse(activity.button(MainActivity.LABEL_A).isEnabled)
        assertTrue(activity.shows("Reconocimiento en el móvil: no"))
    }

    @Test @Config(sdk = [30])
    fun androidAntiguoLoExplica() {
        val activity = Robolectric.buildActivity(MainActivity::class.java).setup().get()
        assertFalse(activity.button(MainActivity.LABEL_A).isEnabled)
        assertTrue(activity.shows("hace falta Android 12"))
    }
}
