package dev.mymouse.dictado

import android.Manifest
import android.app.Activity
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.speech.ModelDownloadListener
import android.speech.RecognitionService
import android.speech.RecognitionSupport
import android.speech.RecognitionSupportCallback
import android.speech.SpeechRecognizer
import android.view.View
import android.view.WindowManager
import android.widget.Button
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView

/** Prototipo de docs/spec-dictado.md §12: comprueba el móvil, dicta un texto conocido y dice qué se ha perdido. */
class MainActivity : Activity() {
    private lateinit var phone: TextView
    private lateinit var download: Button
    private lateinit var modeA: Button
    private lateinit var modeB: Button
    private lateinit var live: TextView
    private lateinit var results: TextView
    private lateinit var share: Button

    private var run: DictationRun? = null
    private var checker: SpeechRecognizer? = null
    private var pending: Boolean? = null
    private var languageStatus = "sin comprobar"
    private val reports = ArrayList<String>()

    private val onDevice: Boolean
        get() = Build.VERSION.SDK_INT >= 31 && SpeechRecognizer.isOnDeviceRecognitionAvailable(this)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val pad = (16 * resources.displayMetrics.density).toInt()
        val column = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(pad, pad, pad, pad) }
        fun text(size: Float, value: String = "", color: Int = Color.WHITE) = TextView(this).apply {
            textSize = size; text = value; setTextColor(color); setPadding(0, pad / 2, 0, pad / 2); column.addView(this)
        }
        fun button(label: String, action: () -> Unit) = Button(this).apply {
            text = label; isAllCaps = false; setOnClickListener { action() }; column.addView(this)
        }
        text(22f, "Dictado (prueba)")
        phone = text(15f, color = 0xFFB3EBFF.toInt())
        download = button("Descargar el español") { downloadLanguage() }.apply { visibility = View.GONE }
        text(15f, "Toca una prueba y lee en voz alta, con una pausa corta al final de cada línea. Al acabar, toca «Terminar».")
        text(18f, PASSAGE.joinToString("\n\n"), 0xFFFFC35A.toInt())
        modeA = button(LABEL_A) { toggle(false) }
        modeB = button(LABEL_B) { toggle(true) }
        live = text(17f)
        results = text(15f, color = 0xFFB3EBFF.toInt())
        share = button("Compartir el informe") { shareReport() }.apply { visibility = View.GONE }
        setContentView(ScrollView(this).apply { fitsSystemWindows = true; setBackgroundColor(0xFF050B14.toInt()); addView(column) })
        refresh()
        checkLanguage()
    }

    override fun onStop() {
        super.onStop()
        run?.abort() // El micrófono nunca sigue abierto con la app fuera de la vista.
    }

    override fun onDestroy() {
        super.onDestroy()
        checker?.destroy()
    }

    private fun refresh() {
        phone.text = phoneReport()
        val listening = run
        modeA.isEnabled = onDevice && (listening == null || !listening.segmented)
        modeB.isEnabled = onDevice && Build.VERSION.SDK_INT >= 33 && (listening == null || listening.segmented)
        modeA.text = if (listening?.segmented == false) "Terminar" else LABEL_A
        modeB.text = if (listening?.segmented == true) "Terminar" else LABEL_B
        share.visibility = if (listening == null) View.VISIBLE else View.GONE
        if (listening != null) window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        else window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
    }

    fun phoneReport(): String {
        val services = packageManager.queryIntentServices(Intent(RecognitionService.SERVICE_INTERFACE), 0)
            .joinToString { it.serviceInfo.packageName }.ifEmpty { "ninguno" }
        val airplane = Settings.Global.getInt(contentResolver, Settings.Global.AIRPLANE_MODE_ON, 0) == 1
        return """
            Móvil: ${Build.MANUFACTURER} ${Build.MODEL}, Android ${Build.VERSION.RELEASE} (API ${Build.VERSION.SDK_INT})
            Reconocimiento en el móvil: ${if (Build.VERSION.SDK_INT < 31) "no, hace falta Android 12" else if (onDevice) "sí" else "no"}
            Español: $languageStatus
            Reconocedores instalados: $services
            Modo avión: ${if (airplane) "sí" else "no"}
        """.trimIndent()
    }

    // --- Idioma ---

    private fun checkLanguage() {
        if (!onDevice) return
        if (Build.VERSION.SDK_INT < 33) {
            languageStatus = "este Android no deja comprobarlo; haz la prueba"
            return refresh()
        }
        checker?.destroy()
        val recognizer = SpeechRecognizer.createOnDeviceSpeechRecognizer(this).also { checker = it }
        recognizer.checkRecognitionSupport(recognizerIntent(), mainExecutor, object : RecognitionSupportCallback {
            override fun onSupportResult(support: RecognitionSupport) {
                fun List<String>.spanish() = filter { it.startsWith("es") }
                val installed = support.installedOnDeviceLanguages.spanish()
                val waiting = support.pendingOnDeviceLanguages.spanish()
                val available = support.supportedOnDeviceLanguages.spanish()
                languageStatus = when {
                    installed.isNotEmpty() -> "instalado $installed"
                    waiting.isNotEmpty() -> "descargándose $waiting"
                    available.isNotEmpty() -> "sin descargar $available"
                    else -> "no aparece en la lista del móvil"
                }
                // Puede haber otro español instalado (es-US): se ofrece igualmente el de España.
                download.visibility = if (LANGUAGE in installed) View.GONE else View.VISIBLE
                refresh()
            }

            override fun onError(error: Int) {
                languageStatus = "no se pudo comprobar: ${DictationRun.errorName(error)}"
                download.visibility = View.VISIBLE
                refresh()
            }
        })
    }

    private fun downloadLanguage() {
        val recognizer = checker ?: return
        if (Build.VERSION.SDK_INT < 33) return
        fun status(value: String) { languageStatus = value; refresh() }
        status("descarga pedida")
        if (Build.VERSION.SDK_INT >= 34) {
            recognizer.triggerModelDownload(recognizerIntent(), mainExecutor, object : ModelDownloadListener {
                override fun onProgress(completedPercent: Int) = status("descargando, $completedPercent %")
                override fun onSuccess() = checkLanguage()
                override fun onScheduled() = status("descarga programada por el sistema; vuelve a abrir la app en un rato")
                override fun onError(error: Int) = status("falló la descarga: ${DictationRun.errorName(error)}")
            })
        } else {
            recognizer.triggerModelDownload(recognizerIntent())
            status("descarga pedida; vuelve a abrir la app en un rato")
        }
    }

    // --- Prueba ---

    private fun toggle(segmented: Boolean) {
        run?.let { return it.stop() }
        if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            pending = segmented
            return requestPermissions(arrayOf(Manifest.permission.RECORD_AUDIO), 1)
        }
        live.text = "Escuchando…"
        run = DictationRun(this, segmented, { final, partial -> live.text = "$final $partial…".trim() }, ::finished)
        refresh()
        run?.start()
    }

    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        val segmented = pending ?: return
        pending = null
        if (grantResults.firstOrNull() == PackageManager.PERMISSION_GRANTED) toggle(segmented)
        else live.text = "Sin permiso de micrófono no se puede probar. Actívalo en los ajustes de la app."
    }

    private fun finished(done: DictationRun) {
        run = null
        live.text = ""
        reports += testReport(done)
        results.text = reports.joinToString("\n\n")
        refresh()
    }

    private fun testReport(done: DictationRun): String {
        val c = Compare.compare(PASSAGE, done.text)
        val gaps = if (done.gaps.isEmpty()) "sin datos" else "media ${done.gaps.average().toInt()} ms, máximo ${done.gaps.max()} ms"
        fun yes(value: Boolean) = if (value) "sí" else "no"
        return """
            PRUEBA ${reports.size + 1}: ${if (done.segmented) "seguida" else "frase a frase"}
            Palabras: ${c.right} de ${c.total} bien, ${c.changed} cambiadas, ${c.lost} perdidas (${c.lostAtStart} al empezar una línea)
            Puntuación: ${yes(done.text.any { it in ".,?¿" })} · Tildes y ñ: ${yes(done.text.any { it in "áéíóúñÁÉÍÓÚÑ" })}
            Sin escuchar entre frases: $gaps
            Frases: ${done.phrases.size} · Tramos: ${done.segments} · Reinicios: ${done.restarts}
            Errores: ${done.errors.joinToString().ifEmpty { "ninguno" }}
            Entendido: ${done.text.ifEmpty { "nada" }}
            [perdidas] y (cambiadas): ${c.marked}
        """.trimIndent()
    }

    private fun shareReport() {
        val report = (listOf(phoneReport()) + reports).joinToString("\n\n")
        startActivity(Intent.createChooser(Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, report), null))
    }

    companion object {
        const val LABEL_A = "Prueba 1: frase a frase"
        const val LABEL_B = "Prueba 2: seguida (Android 13 o superior)"

        /** Sin cifras, que cada reconocedor escribe a su manera, y con tildes, ñ y una pregunta. */
        val PASSAGE = listOf(
            "Mañana por la mañana tengo una reunión con el equipo.",
            "Después quiero terminar el diseño del ratón.",
            "El teclado funciona bien, pero falta el micrófono.",
            "Cuando dejo de hablar, el móvil corta la frase.",
            "Luego vuelve a escuchar y no debería perder nada.",
            "¿Crees que llegará todo el texto al ordenador?",
            "Añade una línea nueva y envía el mensaje.",
            "Con esto ya sabemos si el dictado sirve.",
        )
    }
}
