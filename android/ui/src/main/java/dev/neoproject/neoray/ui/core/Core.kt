package dev.neoproject.neoray.ui.core

import dev.neoproject.neoray.bridge.Bridge
import dev.neoproject.neoray.bridge.BridgeListener
import kotlinx.coroutines.channels.BufferOverflow
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.suspendCancellableCoroutine
import org.json.JSONObject
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/** A message for the user from the core (shown as a snackbar). */
data class Notice(val title: String, val body: String)

class CoreException(message: String) : Exception(message)

/** The screens' view of the C# core: its state as a flow, its messages, and calls by name. */
object Core : BridgeListener {
    private val _state = MutableStateFlow(UiState())
    val state: StateFlow<UiState> = _state

    private val _notices = MutableSharedFlow<Notice>(extraBufferCapacity = 8, onBufferOverflow = BufferOverflow.DROP_OLDEST)
    val notices: SharedFlow<Notice> = _notices

    fun attach() = Bridge.setListener(this)

    override fun onState(stateJson: String) {
        runCatching { UiState.parse(stateJson) }.onSuccess { _state.value = it }
    }

    override fun onEvent(name: String, dataJson: String) {
        if (name == "notice") {
            val o = runCatching { JSONObject(dataJson) }.getOrNull() ?: return
            _notices.tryEmit(Notice(o.optString("title"), o.optString("body")))
        }
    }

    fun notify(title: String, body: String = "") {
        _notices.tryEmit(Notice(title, body))
    }

    /** Runs a core operation; throws [CoreException] with a message fit for the user. */
    suspend fun call(method: String, args: JSONObject = JSONObject()): JSONObject =
        suspendCancellableCoroutine { cont ->
            Bridge.call(method, args.toString()) { result, error ->
                if (!cont.isActive) return@call
                if (error != null) cont.resumeWithException(CoreException(error))
                else cont.resume(runCatching { JSONObject(result ?: "{}") }.getOrDefault(JSONObject()))
            }
        }

    /** Same, but failures become a snackbar instead of an exception. */
    suspend fun tryCall(method: String, args: JSONObject = JSONObject()): JSONObject? =
        try {
            call(method, args)
        } catch (e: CoreException) {
            notify(e.message ?: "Something went wrong")
            null
        }
}

fun json(vararg pairs: Pair<String, Any?>): JSONObject = JSONObject().apply { pairs.forEach { (k, v) -> put(k, v ?: JSONObject.NULL) } }
