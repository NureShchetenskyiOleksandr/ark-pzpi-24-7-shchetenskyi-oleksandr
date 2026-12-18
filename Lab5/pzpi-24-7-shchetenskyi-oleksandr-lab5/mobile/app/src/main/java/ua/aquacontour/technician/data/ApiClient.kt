package ua.aquacontour.technician.data

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import java.io.IOException
import java.security.SecureRandom
import java.security.cert.X509Certificate
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager

/** Результат запиту: відповідь сервера, або мережева помилка (сервер недоступний). */
sealed interface ApiResult<out T> {
    data class Ok<T>(val value: T, val status: Int) : ApiResult<T>
    data class Failed(val status: Int, val message: String) : ApiResult<Nothing>
    data class Network(val message: String) : ApiResult<Nothing>
}

val AppJson = Json {
    ignoreUnknownKeys = true
    explicitNulls = false
    coerceInputValues = true
}

/** Клієнт REST API сервера; уся робота з мережею виконується поза основним потоком. */
class ApiClient(
    private val baseUrl: () -> String,
    private val token: () -> String?,
    allowSelfSigned: Boolean,
) {
    private val http: OkHttpClient = OkHttpClient.Builder()
        .connectTimeout(10, TimeUnit.SECONDS)
        .readTimeout(30, TimeUnit.SECONDS)
        .writeTimeout(30, TimeUnit.SECONDS)
        .apply { if (allowSelfSigned) trustEverything(this) }
        .build()

    /** Для випробувального стенда із самопідписаним сертифікатом; вмикається явно в налаштуваннях. */
    private fun trustEverything(builder: OkHttpClient.Builder) {
        val manager = object : X509TrustManager {
            override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) = Unit
            override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) = Unit
            override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
        }
        val context = SSLContext.getInstance("TLS").apply { init(null, arrayOf(manager), SecureRandom()) }
        builder.sslSocketFactory(context.socketFactory, manager).hostnameVerifier { _, _ -> true }
    }

    suspend fun <T> call(
        method: String,
        path: String,
        body: String? = null,
        parse: (String) -> T,
    ): ApiResult<T> = withContext(Dispatchers.IO) {
        val builder = Request.Builder().url(baseUrl().trimEnd('/') + "/api/v1" + path)
        token()?.let { builder.header("Authorization", "Bearer $it") }
        val requestBody = body?.toRequestBody("application/json".toMediaType())
        builder.method(method, requestBody ?: if (method == "GET") null else "".toRequestBody())
        try {
            http.newCall(builder.build()).execute().use { response ->
                val text = response.body?.string().orEmpty()
                if (response.isSuccessful) {
                    ApiResult.Ok(parse(text), response.code)
                } else {
                    ApiResult.Failed(response.code, problemTitle(text) ?: "HTTP ${response.code}")
                }
            }
        } catch (e: IOException) {
            ApiResult.Network(e.message ?: "network")
        } catch (e: IllegalArgumentException) {
            ApiResult.Network("bad address")   // некоректна адреса сервера
        }
    }

    private fun problemTitle(text: String): String? = try {
        AppJson.parseToJsonElement(text).let { (it as? kotlinx.serialization.json.JsonObject)?.get("title") }
            ?.let { (it as? kotlinx.serialization.json.JsonPrimitive)?.content }
    } catch (e: Exception) {
        null
    }

    suspend fun login(email: String, password: String): ApiResult<TokenResponse> =
        call("POST", "/auth/login", AppJson.encodeToString(LoginRequest(email, password))) {
            AppJson.decodeFromString<TokenResponse>(it)
        }

    suspend fun objects(): ApiResult<List<WaterObjectDto>> =
        call("GET", "/objects") { AppJson.decodeFromString<List<WaterObjectDto>>(it) }

    suspend fun tasks(): ApiResult<List<ServiceTaskDto>> =
        call("GET", "/service-tasks") { AppJson.decodeFromString<List<ServiceTaskDto>>(it) }

    suspend fun submitReport(taskId: String, bodyJson: String): ApiResult<Unit> =
        call("POST", "/service-tasks/$taskId/report", bodyJson) { }

    suspend fun uploadPhoto(taskId: String, request: PhotoUploadRequest): ApiResult<Unit> =
        call("POST", "/service-tasks/$taskId/photos", AppJson.encodeToString(request)) { }
}
