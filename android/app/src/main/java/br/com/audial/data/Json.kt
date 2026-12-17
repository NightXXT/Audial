package br.com.audial.data

import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive

// Leitura solta das respostas do InnerTube: qualquer caminho que não existe vira JsonNull, nunca erro.

operator fun JsonElement?.get(name: String): JsonElement =
    (this as? JsonObject)?.get(name) ?: JsonNull

val JsonElement?.str: String?
    get() = (this as? JsonPrimitive)?.takeIf { it.isString }?.content

val JsonElement?.items: List<JsonElement>
    get() = (this as? JsonArray) ?: emptyList()

val JsonElement?.isObject: Boolean get() = this is JsonObject

/** "simpleText" ou a soma dos "runs". */
val JsonElement?.text: String
    get() = this["simpleText"].str ?: this["runs"].items.joinToString("") { it["text"].str ?: "" }

/** Todos os valores com esse nome, em qualquer profundidade (sem descer dentro de um achado). */
fun JsonElement?.find(name: String): Sequence<JsonElement> = sequence {
    when (val node = this@find) {
        is JsonObject -> for ((key, value) in node) {
            if (key == name) yield(value) else yieldAll(value.find(name))
        }
        is JsonArray -> for (item in node) yieldAll(item.find(name))
        else -> Unit
    }
}

fun JsonElement?.firstString(name: String): String? = find(name).mapNotNull { it.str }.firstOrNull()
