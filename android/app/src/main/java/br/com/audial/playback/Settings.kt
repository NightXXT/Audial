package br.com.audial.playback

import android.content.Context
import android.content.SharedPreferences
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow

/** Ajustes simples do app (SharedPreferences). */
object Settings {
    private lateinit var prefs: SharedPreferences
    private val _changes = MutableStateFlow(0)
    val changes: StateFlow<Int> = _changes

    fun init(context: Context) {
        prefs = context.getSharedPreferences("audial", Context.MODE_PRIVATE)
        StreamResolver.dataSaver = dataSaver
    }

    private fun changed() { _changes.value++ }

    /** "Continuar tocando": quando a fila acaba, entram músicas parecidas. */
    var continuePlaying: Boolean
        get() = prefs.getBoolean("continuar", true)
        set(value) { prefs.edit().putBoolean("continuar", value).apply(); changed() }

    /** "Economia de dados": o Opus mais leve (~50–70 kbps) no lugar do melhor. */
    var dataSaver: Boolean
        get() = prefs.getBoolean("economia", false)
        set(value) { prefs.edit().putBoolean("economia", value).apply(); StreamResolver.dataSaver = value; changed() }

    /** Já passou pela tela de boas-vindas. */
    var welcomed: Boolean
        get() = prefs.getBoolean("boas_vindas", false)
        set(value) { prefs.edit().putBoolean("boas_vindas", value).apply(); changed() }

    /** De onde vêm as cores do app: "cover" (a capa que está tocando), "wallpaper" (Material You) ou "audial" (rosa). */
    var colorSource: String
        get() = prefs.getString("cores", null) ?: "cover"
        set(value) { prefs.edit().putString("cores", value).apply(); changed() }

    /** Procura e baixa atualizações sozinho (a instalação ainda pede a confirmação da pessoa). */
    var autoUpdate: Boolean
        get() = prefs.getBoolean("atualizar_sozinho", true)
        set(value) { prefs.edit().putBoolean("atualizar_sozinho", value).apply(); changed() }

    /** A música continua sozinha entre o PC e o celular (sair de casa, chegar, entrar no carro): [Handoff]. */
    var handoff: Boolean
        get() = prefs.getBoolean("continuar_entre", true)
        set(value) { prefs.edit().putBoolean("continuar_entre", value).apply(); changed() }

    /** Modo estrada ([RoadMode]): adianta as próximas da fila para tocar sem sinal. */
    var roadMode: Boolean
        get() = prefs.getBoolean("estrada", false)
        set(value) { prefs.edit().putBoolean("estrada", value).apply(); changed(); RoadMode.settingsChanged() }

    /** Quantas músicas da fila o modo estrada adianta: 10, 30 ou 100. */
    var roadCount: Int
        get() = prefs.getInt("estrada_quantas", 30)
        set(value) { prefs.edit().putInt("estrada_quantas", value).apply(); changed(); RoadMode.settingsChanged() }

    /** O modo estrada pode adiantar pelos dados móveis (a mesma quantidade do Wi-Fi). */
    var roadMobile: Boolean
        get() = prefs.getBoolean("estrada_dados", false)
        set(value) { prefs.edit().putBoolean("estrada_dados", value).apply(); changed(); RoadMode.settingsChanged() }

    /** Quando procurou atualização pela última vez (no máximo a cada 6 h: o GitHub limita os pedidos). */
    var lastUpdateCheck: Long
        get() = prefs.getLong("atualizacao_olhada", 0L)
        set(value) { prefs.edit().putLong("atualizacao_olhada", value).apply() }

    /** Fundo preto puro: "auto" (liga em tela que parece OLED/AMOLED), "on" ou "off". */
    var blackBackground: String
        get() = prefs.getString("preto_puro", null) ?: "auto"
        set(value) { prefs.edit().putString("preto_puro", value).apply(); changed() }

    /** Neve caindo dentro da caixa de pesquisa. */
    var searchSnow: Boolean
        get() = prefs.getBoolean("neve_busca", true)
        set(value) { prefs.edit().putBoolean("neve_busca", value).apply(); changed() }

    /** Buscas recentes (até 8, a mais nova primeiro). */
    val recentSearches: List<String>
        get() = prefs.getString("buscas_recentes", "").orEmpty().split('\n').filter { it.isNotBlank() }

    fun addRecentSearch(query: String) {
        val list = (listOf(query) + recentSearches.filterNot { it.equals(query, ignoreCase = true) }).take(8)
        prefs.edit().putString("buscas_recentes", list.joinToString("\n")).apply(); changed()
    }

    fun removeRecentSearch(query: String) {
        prefs.edit().putString("buscas_recentes", recentSearches.filter { it != query }.joinToString("\n")).apply(); changed()
    }
}
