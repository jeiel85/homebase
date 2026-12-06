package io.github.jeiel85.homebase.push

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/** #128: a self-hosted push server on a private address is named in the settings instead of failing unseen. */
class PushEndpointCheckTest {
    @Test
    fun public_servers_pass() {
        assertNull(PushEndpointCheck.privateHost("https://ntfy.sh/upAbCdEf?up=1"))
        assertNull(PushEndpointCheck.privateHost("https://push.example.com/up123"))
        assertNull(PushEndpointCheck.privateHost("https://8.8.8.8/up"))
        assertNull(PushEndpointCheck.privateHost("not a url"))
    }

    @Test
    fun private_local_and_tailnet_servers_are_named() {
        assertEquals("192.168.0.10", PushEndpointCheck.privateHost("https://192.168.0.10:8443/up1"))
        assertEquals("10.1.2.3", PushEndpointCheck.privateHost("https://10.1.2.3/up1"))
        assertEquals("100.101.1.2", PushEndpointCheck.privateHost("https://100.101.1.2/up1"))
        assertEquals("ntfy.tail1234.ts.net", PushEndpointCheck.privateHost("https://ntfy.tail1234.ts.net/up1"))
        assertEquals("ntfy.local", PushEndpointCheck.privateHost("https://ntfy.local/up1"))
        assertEquals("nas", PushEndpointCheck.privateHost("https://NAS/up1"))
        assertEquals("fd00::1", PushEndpointCheck.privateHost("https://[fd00::1]/up1"))
    }
}
