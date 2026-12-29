package io.github.jeiel85.homebase.ui

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import io.github.jeiel85.homebase.data.PcStore
import io.github.jeiel85.homebase.net.HomebaseApi
import io.github.jeiel85.homebase.push.NotificationGroups
import io.github.jeiel85.homebase.push.PushRegistrar
import io.github.jeiel85.homebase.push.PushState
import kotlinx.coroutines.launch

/**
 * "받을 알림": which kinds of PC notification come to this phone (DECISIONS M-25). One switch per
 * [NotificationGroups] group plus two presets. The choice applies to every paired PC and is sent with
 * the push subscription, so the PC does not send what is off (and spends none of the relay's daily
 * quota on it). Muting single apps or single PCs stays in Android's notification settings.
 */
@Composable
fun NotificationCategories(store: PcStore, api: HomebaseApi) {
    val context = LocalContext.current
    val hb = Hb.colors
    val state = remember(context) { PushState(context) }
    var muted by remember { mutableStateOf(state.mutedCategories) }
    var chargeReminders by remember { mutableStateOf(state.chargeReminders) }
    val introduced = remember { store.all().filter { it.introduced }.map { it.displayName } }

    fun apply(next: Set<String>) {
        if (next == muted) return
        state.mutedCategories = next
        muted = next
        // Tell every PC now; one that is offline hears it on the next contact (the sync key includes the choice).
        PushRegistrar.forgetSynced()
        val app = context.applicationContext
        PushRegistrar.scope.launch { PushRegistrar.ensureAll(app, api, store) }
    }

    Column(Modifier.padding(vertical = 6.dp)) {
        Text("받을 알림", style = MaterialTheme.typography.titleSmall, color = hb.ink, modifier = Modifier.padding(top = 6.dp))
        Text(
            "끈 종류는 PC가 이 휴대폰으로 보내지 않습니다. 연결한 모든 휴대폰에서 끈 종류는 PC에 연결한 Telegram으로도 보내지 않습니다. " +
                "앱 하나나 PC 하나만 끄려면 Android 알림 설정에서 끕니다. " +
                "팝업·소리·진동·묶음은 아래 '알림 우선순위'에서 정합니다.",
            style = MaterialTheme.typography.bodySmall,
            color = hb.inkSoft,
        )
        Row {
            TextButton(onClick = { apply(emptySet()) }) { Text("모두 받기") }
            TextButton(onClick = { apply(NotificationGroups.ALL_BUT_TOASTS) }) { Text("앱 알림만") }
        }
        NotificationGroups.ALL.forEach { group ->
            val on = group.categories.none { it in muted }
            SettingsSwitchRow(
                title = group.label,
                description = group.description,
                checked = on,
                onCheckedChange = { checked ->
                    apply(if (checked) muted - group.categories.toSet() else muted + group.categories)
                },
            )
            if (group.key == NotificationGroups.AGENT_APPROVAL && on) {
                NotificationGroups.introducedNote(introduced)?.let {
                    Text(it, style = MaterialTheme.typography.bodySmall, color = hb.inkSoft, modifier = Modifier.padding(bottom = 6.dp))
                }
            }
            if (NotificationGroups.DEVICE in group.categories && on) {
                Column(Modifier.padding(start = 16.dp)) {
                    SettingsSwitchRow(
                        title = "배터리 충전 완료 알림",
                        description = "다른 기기의 ‘배터리 모아’가 보낸 충전 완료 알림을 이 휴대폰에서 받습니다. 꺼도 배터리 부족 알림은 받습니다.",
                        checked = chargeReminders,
                        onCheckedChange = {
                            state.chargeReminders = it
                            chargeReminders = it
                        },
                    )
                }
            }
        }
    }
}
