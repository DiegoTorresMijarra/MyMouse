package dev.mymouse.dictado

import android.annotation.SuppressLint
import android.content.Context
import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.speech.RecognitionListener
import android.speech.RecognizerIntent
import android.speech.SpeechRecognizer

const val LANGUAGE = "es-ES"

fun recognizerIntent(segmented: Boolean = false) = Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH).apply {
    putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
    putExtra(RecognizerIntent.EXTRA_LANGUAGE, LANGUAGE)
    putExtra(RecognizerIntent.EXTRA_PARTIAL_RESULTS, true)
    if (Build.VERSION.SDK_INT >= 33) {
        putExtra(RecognizerIntent.EXTRA_ENABLE_FORMATTING, RecognizerIntent.FORMATTING_OPTIMIZE_QUALITY)
        if (segmented) {
            val silence = RecognizerIntent.EXTRA_SPEECH_INPUT_COMPLETE_SILENCE_LENGTH_MILLIS
            putExtra(RecognizerIntent.EXTRA_SEGMENTED_SESSION, silence)
            putExtra(silence, 10_000)
        }
    }
}

/**
 * Una prueba de dictado. Solo usa el reconocedor del propio móvil: si no lo hay, falla, y nunca pasa a otro.
 * [segmented]: una sesión seguida (Android 13) en vez de volver a escuchar tras cada frase. Todo en el hilo principal.
 */
class DictationRun(
    private val context: Context,
    val segmented: Boolean,
    private val onText: (final: String, partial: String) -> Unit,
    private val onEnd: (DictationRun) -> Unit,
) : RecognitionListener {
    val phrases = ArrayList<String>()

    /** Milisegundos sin escuchar entre una frase y la siguiente. */
    val gaps = ArrayList<Long>()

    /** Códigos de error recibidos, también los que no cortan la prueba. */
    val errors = ArrayList<String>()
    var segments = 0
        private set
    var restarts = 0
        private set
    val text get() = phrases.joinToString(" ")

    private val handler = Handler(Looper.getMainLooper())
    private var recognizer: SpeechRecognizer? = null
    private var partial = ""
    private var deafSince = 0L
    private var busy = 0
    private var stopping = false
    private var ended = false

    @SuppressLint("NewApi") // La pantalla no deja empezar por debajo de Android 12.
    fun start() {
        try {
            recognizer = SpeechRecognizer.createOnDeviceSpeechRecognizer(context).also { it.setRecognitionListener(this) }
            listen()
        } catch (e: RuntimeException) {
            errors += "no se pudo crear: ${e.javaClass.simpleName}"
            end()
        }
    }

    /** Termina y espera un momento a que llegue la última frase. */
    fun stop() {
        if (ended || stopping) return
        stopping = true
        recognizer?.stopListening()
        handler.postDelayed(::end, LAST_PHRASE_MS)
    }

    /** Corta ya, sin esperar (al salir de la app). */
    fun abort() = end()

    private fun listen() {
        if (!ended && !stopping) recognizer?.startListening(recognizerIntent(segmented))
    }

    private fun end() {
        if (ended) return
        ended = true
        handler.removeCallbacksAndMessages(null)
        // Si la última frase no llegó a cerrarse, cuenta lo último que se vio.
        if (partial.isNotBlank()) phrases += partial
        partial = ""
        recognizer?.destroy()
        recognizer = null
        onEnd(this)
    }

    private fun phrase(bundle: Bundle?) {
        val best = bundle?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION)?.firstOrNull().orEmpty()
        val phrase = best.ifBlank { partial }
        if (phrase.isNotBlank()) phrases += phrase.trim()
        partial = ""
        onText(text, "")
    }

    private fun again(delayMs: Long = 0) {
        if (stopping) return end()
        restarts++
        handler.postDelayed(::listen, delayMs)
    }

    override fun onReadyForSpeech(params: Bundle?) {
        if (ended) return
        if (deafSince > 0) gaps += SystemClock.elapsedRealtime() - deafSince
        deafSince = 0
    }

    override fun onEndOfSpeech() {
        if (!ended && !segmented) deafSince = SystemClock.elapsedRealtime()
    }

    override fun onPartialResults(partialResults: Bundle?) {
        if (ended) return
        partial = partialResults?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION)?.firstOrNull() ?: return
        onText(text, partial)
    }

    override fun onResults(results: Bundle?) {
        if (ended) return
        if (deafSince == 0L) deafSince = SystemClock.elapsedRealtime()
        phrase(results)
        again()
    }

    override fun onSegmentResults(segmentResults: Bundle) {
        if (ended) return
        segments++
        phrase(segmentResults)
    }

    override fun onEndOfSegmentedSession() {
        if (ended) return
        deafSince = SystemClock.elapsedRealtime()
        again()
    }

    override fun onError(error: Int) {
        if (ended) return
        errors += errorName(error)
        if (stopping) return end()
        if (deafSince == 0L) deafSince = SystemClock.elapsedRealtime()
        // Un error a mitad de frase no trae resultado: se conserva lo último que se vio.
        phrase(null)
        when (error) {
            SpeechRecognizer.ERROR_NO_MATCH, SpeechRecognizer.ERROR_SPEECH_TIMEOUT -> again()
            SpeechRecognizer.ERROR_RECOGNIZER_BUSY, SpeechRecognizer.ERROR_CLIENT ->
                if (++busy <= MAX_BUSY) { recognizer?.cancel(); again(RETRY_MS) } else end()
            else -> end()
        }
    }

    override fun onBeginningOfSpeech() { busy = 0 }
    override fun onRmsChanged(rmsdB: Float) = Unit
    override fun onBufferReceived(buffer: ByteArray?) = Unit
    override fun onEvent(eventType: Int, params: Bundle?) = Unit

    companion object {
        const val LAST_PHRASE_MS = 3_000L
        const val RETRY_MS = 500L
        const val MAX_BUSY = 3

        fun errorName(error: Int) = when (error) {
            1 -> "sin red a tiempo"
            2 -> "red"
            3 -> "audio"
            4 -> "servidor"
            5 -> "cliente"
            6 -> "no se oyó nada"
            7 -> "no se entendió"
            8 -> "reconocedor ocupado"
            9 -> "sin permiso"
            10 -> "demasiadas peticiones"
            11 -> "servicio desconectado"
            12 -> "idioma no admitido"
            13 -> "idioma sin descargar"
            14 -> "no puede comprobar idiomas"
            15 -> "no informa de la descarga"
            else -> "desconocido"
        } + " ($error)"
    }
}
