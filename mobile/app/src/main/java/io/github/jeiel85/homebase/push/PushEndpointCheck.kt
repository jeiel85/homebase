package io.github.jeiel85.homebase.push

import io.github.jeiel85.homebase.net.RouteSelector
import java.net.URI

/**
 * Whether a PC will take this phone's push endpoint. A PC sends pushes only to a public https server: it refuses an
 * endpoint on a private, local or tailnet address when the phone registers and again when it connects (`PushPayload`
 * on the PC, against server-side request forgery). A self-hosted ntfy on the home network or the tailnet therefore
 * registers with the distributor fine yet never gets a push from a PC, and the PC's refusal only reached the log
 * (#128). The settings row says so with this. The PC's name and address rules, plus the home-network suffixes
 * (`.lan`, `.home.arpa`) whose names resolve to the private addresses the PC refuses when it connects; any other
 * name only DNS reveals as private (a public-looking name pointing at 192.168.x) is caught by the PC alone.
 */
object PushEndpointCheck {
    /** The host of [endpoint] when a PC would refuse it for being private or local, else null. */
    fun privateHost(endpoint: String): String? {
        val uri = try {
            URI(endpoint)
        } catch (_: Exception) {
            return null
        }
        val host = uri.host?.trim()?.trimEnd('.')?.removePrefix("[")?.removeSuffix("]")?.lowercase() ?: return null
        if (host.isEmpty()) return null
        return host.takeIf { isPrivate(it) }
    }

    internal fun isPrivate(host: String): Boolean {
        RouteSelector.ipv4(host)?.let { return isPrivateIpv4(it) }
        if (host.contains(':')) return isPrivateIpv6(host)
        return host == "localhost" || !host.contains('.') ||
            listOf(".localhost", ".local", ".internal", ".lan", ".home.arpa").any { host.endsWith(it) } ||
            // MagicDNS names resolve to the tailnet's 100.64/10 addresses, which the PC refuses when it connects.
            host.endsWith(".ts.net")
    }

    private fun isPrivateIpv4(ip: Int): Boolean {
        val a = (ip ushr 24) and 0xFF
        val b = (ip ushr 16) and 0xFF
        return a == 0 || a == 10 || a == 127 || (a == 100 && (b and 0xC0) == 64) || (a == 169 && b == 254) ||
            (a == 172 && b in 16..31) || (a == 192 && b == 168) || a >= 224
    }

    private fun isPrivateIpv6(host: String): Boolean {
        val h = host.lowercase()
        return h == "::1" || h == "::" || h.startsWith("fe8") || h.startsWith("fe9") || h.startsWith("fea") ||
            h.startsWith("feb") || h.startsWith("fc") || h.startsWith("fd") || h.startsWith("ff")
    }

    /** What the settings row says under a private endpoint. */
    fun warning(host: String): String =
        "푸시 서버 주소($host)가 집 안·사설망 주소라 PC가 이곳으로 알림을 보내지 않습니다. PC는 보안상 인터넷에서 닿는 " +
            "공개 https 푸시 서버로만 보냅니다. ntfy를 직접 운영한다면 공개 https 주소로 열거나 ntfy 앱의 서버를 ntfy.sh 같은 공개 서버로 바꿔 주세요."
}
