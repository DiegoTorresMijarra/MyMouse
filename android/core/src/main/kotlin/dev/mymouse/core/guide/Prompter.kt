package dev.mymouse.core.guide

/** La frase de estado que abre el prompter; la app la traduce a su texto (es/en). */
enum class PrompterStatus { INTRO_FIRST, INTRO, DEMO, USER_TURN, DONE, DONE_LAST, SKIPPED }

/**
 * Lo que enseña el prompter (el teleprompter de la parte baja del trackpad, v7.5): una frase de estado, como mucho dos pasos (el
 * actual y el siguiente, que se dibuja atenuado) y, en el de 3 dedos, su aviso. [steps] ya viene recortado y [currentRow] dice cuál
 * de las filas es la del paso en curso (-1 si ninguna).
 */
data class PrompterContent(
    val status: PrompterStatus,
    val steps: List<IndexedStep>,
    val currentRow: Int,
    val showNote: Boolean,
) {
    /** Un paso con su número (empieza en 1) dentro del gesto. */
    data class IndexedStep(val number: Int, val progress: StepProgress)
}

object Prompter {
    /**
     * Qué se enseña en cada fase. [firstTime]: aún no se ha superado ni saltado nada (la intro explica que se aprende sin el PC y es
     * lo único que se ve). Con el gesto hecho o saltado solo queda la frase de estado; el resto de fases añaden el paso en curso y el
     * siguiente.
     */
    fun content(
        phase: PracticePhase,
        challenge: Challenge,
        steps: List<StepProgress>,
        firstTime: Boolean,
        canNext: Boolean,
    ): PrompterContent {
        val status = when (phase) {
            PracticePhase.INTRO -> if (firstTime) PrompterStatus.INTRO_FIRST else PrompterStatus.INTRO
            PracticePhase.DEMO -> PrompterStatus.DEMO
            PracticePhase.USER_TURN -> PrompterStatus.USER_TURN
            PracticePhase.DONE -> if (canNext) PrompterStatus.DONE else PrompterStatus.DONE_LAST
            PracticePhase.SKIPPED -> PrompterStatus.SKIPPED
        }
        val note = challenge == Challenge.THREE_FINGERS &&
            (phase == PracticePhase.INTRO || phase == PracticePhase.USER_TURN || phase == PracticePhase.SKIPPED)
        val withSteps = status != PrompterStatus.INTRO_FIRST && phase != PracticePhase.DONE && phase != PracticePhase.SKIPPED
        if (!withSteps || steps.isEmpty()) return PrompterContent(status, emptyList(), -1, note)
        // El paso en curso; si no hay (todos pendientes o todos hechos), el primero pendiente o, con todos hechos, el primero.
        val focus = steps.indexOfFirst { it.state == StepState.CURRENT }
            .takeIf { it >= 0 } ?: steps.indexOfFirst { it.state == StepState.PENDING }.takeIf { it >= 0 } ?: 0
        val rows = steps.withIndex().filter { it.index == focus || it.index == focus + 1 }
            .map { PrompterContent.IndexedStep(it.index + 1, it.value) }
        return PrompterContent(status, rows, rows.indexOfFirst { it.progress.state == StepState.CURRENT }, note)
    }
}
