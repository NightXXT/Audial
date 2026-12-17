package br.com.audial

import android.content.Context
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/** O log do app (Configurações → "Ver log"): as últimas linhas, num arquivo da pasta do app. */
object Log {
    private var file: File? = null
    private val time = SimpleDateFormat("dd/MM HH:mm:ss", Locale.ROOT)

    fun init(context: Context) {
        file = File(context.filesDir, "log.txt").also { f ->
            if (f.length() > 256 * 1024) f.writeText(f.readText().takeLast(64 * 1024))
        }
        write("Audial ${BuildConfig.VERSION_NAME} aberto")
    }

    @Synchronized
    fun write(message: String) {
        android.util.Log.i("Audial", message)
        runCatching { file?.appendText("${time.format(Date())}  $message\n") }
    }

    fun read(): String = runCatching { file?.readText() }.getOrNull().orEmpty()
}
