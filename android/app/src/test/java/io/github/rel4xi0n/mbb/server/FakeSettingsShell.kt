package io.github.rel4xi0n.mbb.server

/** A shell that only knows `settings get|put|delete system <key> [value]`, backed by [values]. */
class FakeSettingsShell(val values: MutableMap<String, String>) : Shell {
    val calls = mutableListOf<List<String>>()

    override fun run(vararg args: String): String {
        calls += args.toList()
        val key = args[3]
        return when (args[1]) {
            "get" -> values[key] ?: "null"
            "put" -> { values[key] = args[4]; "" }
            "delete" -> { values.remove(key); "Deleted 1 rows" }
            else -> error("unexpected ${args.toList()}")
        }
    }
}
