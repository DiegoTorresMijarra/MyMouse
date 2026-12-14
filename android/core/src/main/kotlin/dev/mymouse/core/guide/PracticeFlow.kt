package dev.mymouse.core.guide

/** En qué punto está el gesto que se practica (docs/spec-v7-guia.md §2.8). */
enum class PracticePhase {
    /** Se presenta el gesto y se espera a que se pulse Play. El trackpad ya responde, por si se quiere probar sin ver la demo. */
    INTRO,

    /** Los dedos fantasma hacen el gesto; el trackpad no recibe toques. */
    DEMO,

    /** Turno del usuario: se ve la plantilla del gesto sobre el trackpad. */
    USER_TURN,

    /** El gesto está superado. */
    DONE,

    /** Se ha saltado y no queda otro gesto al que pasar. */
    SKIPPED,
}

/**
 * La máquina de estados de la zona de práctica ("¿Cómo funciona MyMouse?"): un gesto cada vez, con Intro → Demo → Turno del usuario
 * → Hecho o Saltado, y Atrás, Repetir demo, Saltar y Siguiente. No dibuja ni mide tiempo: la vista le dice qué ha pasado
 * ([play], [demoFinished], [completed]) y dibuja lo que expone.
 *
 * - **Saltar** no cuenta como completado: pasa al siguiente gesto sin superar y lo recuerda en [skipped]. Los saltados se vuelven a
 *   ofrecer cuando no queda ninguno sin tocar.
 * - **Siguiente** solo se puede usar con el gesto superado ([canNext]); no se avanza solo.
 * - Superar un gesto cualquiera (aunque no sea el actual) lo anota en [done]; si es el actual, pasa a [PracticePhase.DONE].
 */
class PracticeFlow(
    val challenges: List<Challenge>,
    initiallyDone: Set<Challenge> = emptySet(),
    start: Challenge? = null,
) {
    init {
        require(challenges.isNotEmpty()) { "sin gestos" }
    }

    private val _done = initiallyDone.filter { it in challenges }.toMutableSet()
    val done: Set<Challenge> get() = _done

    private val _skipped = mutableSetOf<Challenge>()

    /** Los gestos saltados (solo de esta sesión). */
    val skipped: Set<Challenge> get() = _skipped

    /** El gesto en curso: el pedido, o el primero que falta. */
    var challenge: Challenge = start?.takeIf { it in challenges } ?: challenges.firstOrNull { it !in _done } ?: challenges.first()
        private set

    var phase: PracticePhase = PracticePhase.INTRO
        private set

    /** Cuántas veces se ha lanzado la demo del gesto en curso (para que la vista sepa que hay que empezar una nueva). */
    var demoRuns: Int = 0
        private set

    val index: Int get() = challenges.indexOf(challenge)

    val canBack: Boolean get() = index > 0

    /** Siguiente solo con el gesto superado y otro al que ir. No cuenta la demo: durante ella no se cambia de gesto con Siguiente. */
    val canNext: Boolean get() = challenge in _done && phase != PracticePhase.DEMO && target() != null

    /** Se puede saltar si hay otro gesto al que ir. */
    val canSkip: Boolean get() = target() != null

    /** ¿Se muestra la plantilla sobre el trackpad? Solo en el turno del usuario. */
    val showsTemplate: Boolean get() = phase == PracticePhase.USER_TURN

    /** ¿Los dedos del usuario llegan al trackpad? No durante la demo. */
    val acceptsTouch: Boolean get() = phase != PracticePhase.DEMO

    /** Pulsar Play: empieza la demo del gesto en curso. */
    fun play() = startDemo()

    /** Repetir la demo, desde cualquier punto. */
    fun repeatDemo() = startDemo()

    private fun startDemo() {
        phase = PracticePhase.DEMO
        demoRuns++
    }

    /** La demo se corta antes de acabar (se sale de la pantalla, se gira el móvil): vuelve a la intro del gesto. */
    fun cancelDemo() {
        if (phase == PracticePhase.DEMO) phase = PracticePhase.INTRO
    }

    /** La demo ha llegado al final: le toca al usuario. */
    fun demoFinished() {
        if (phase == PracticePhase.DEMO) phase = PracticePhase.USER_TURN
    }

    /** El usuario ha superado [c] (el escritorio de la práctica lo dice). */
    fun completed(c: Challenge) {
        if (c !in challenges) return
        _done += c
        _skipped -= c
        if (c == challenge && phase != PracticePhase.DEMO) phase = PracticePhase.DONE
    }

    /** Elegir un gesto en la lista: vuelve a pedirlo (aunque estuviera saltado) desde la intro. */
    fun select(c: Challenge) {
        if (c !in challenges) return
        _skipped -= c
        goTo(c)
    }

    /** Saltar: pasa al siguiente gesto sin darlo por hecho. Sin otro gesto al que ir, queda en [PracticePhase.SKIPPED]. */
    fun skip(): Boolean {
        if (challenge !in _done) _skipped += challenge
        val to = target()
        if (to == null) {
            if (challenge !in _done) phase = PracticePhase.SKIPPED
            return false
        }
        goTo(to)
        return true
    }

    /** Siguiente (con el gesto superado). */
    fun next(): Boolean {
        if (!canNext) return false
        goTo(target() ?: return false)
        return true
    }

    /** Atrás: el gesto anterior de la lista. */
    fun back(): Boolean {
        if (!canBack) return false
        goTo(challenges[index - 1])
        return true
    }

    /**
     * El gesto al que lleva Saltar o Siguiente: el primero, desde el actual y dando la vuelta, que no está superado ni saltado; si
     * no hay, el primero saltado. Nulo si no queda ninguno.
     */
    fun target(): Challenge? {
        val order = challenges.drop(index + 1) + challenges.take(index)
        return order.firstOrNull { it !in _done && it !in _skipped } ?: order.firstOrNull { it !in _done }
    }

    private fun goTo(c: Challenge) {
        challenge = c
        phase = PracticePhase.INTRO
    }
}
