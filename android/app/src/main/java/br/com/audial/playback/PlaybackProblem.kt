package br.com.audial.playback

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow

/**
 * Por que a música parou, em palavras. O serviço descobre (só ele vê a causa inteira) e a tela mostra. Antes, todo erro
 * virava "o YouTube recusou ou a internet caiu", até quando quem falhava era a caixa Bluetooth.
 */
object PlaybackProblem {
    /** O motivo do erro do player. Nulo: não identificado (a tela usa o texto geral). */
    @Volatile
    var text: String? = null
        private set

    private val _now = MutableStateFlow<String?>(null)

    /** Aviso que aparece mesmo sem o player em erro: tentando a caixa de novo, ele diz "tocando" e não sai som. */
    val now: StateFlow<String?> = _now

    fun set(text: String?, now: Boolean = false) {
        this.text = text
        _now.value = text.takeIf { now }
    }
}
