package br.com.audial.data

import android.os.SystemClock

/**
 * O YouTube recusou uma busca por excesso de pedidos da rede da pessoa: a busca descansa 1, 3 e depois 5 minutos, sem
 * pedir nada, porque insistir só estica a recusa. A primeira resposta boa zera a conta.
 */
object SearchPause {
    private val waits = longArrayOf(60_000, 180_000, 300_000)
    private var until = 0L
    private var times = 0

    /** Quantos segundos faltam para poder pedir de novo (0: pode). */
    @Synchronized
    fun secondsLeft(): Int = ((until - SystemClock.elapsedRealtime()).coerceAtLeast(0) + 999).toInt() / 1000

    @Synchronized
    fun refused() {
        if (secondsLeft() > 0) return // pedidos que já estavam no ar: contam uma vez só
        until = SystemClock.elapsedRealtime() + waits[times.coerceAtMost(waits.lastIndex)]
        times++
    }

    @Synchronized
    fun answered() { times = 0; until = 0 }
}
