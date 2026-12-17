// SPDX-License-Identifier: GPL-3.0-only
// AndroidDesk. Extracted route policies and row types from V+ PcView.kt and AppView.kt.
package com.limelight
import com.limelight.computers.hasTrustedRouteState
import com.limelight.nvstream.http.*
import com.limelight.nvstream.http.NvHTTP.DisplayInfo
import com.limelight.ui.VIRTUAL_DISPLAY_ID
import java.security.cert.X509Certificate
import kotlinx.coroutines.*

internal class PcViewExitGate(private val timeoutMillis: Long = 2_000L) {
    private var armedUntil = 0L

    fun requestExit(nowMillis: Long): Boolean {
        if (armedUntil != 0L && nowMillis <= armedUntil) {
            armedUntil = 0L
            return true
        }
        armedUntil = nowMillis + timeoutMillis
        return false
    }

    fun cancel() {
        armedUntil = 0L
    }
}

internal fun resolveSunshineWebUiUrl(details: ComputerDetails): String? {
    val legacy = sequenceOf(details.activeAddress, details.localAddress, details.manualAddress,
        details.remoteAddress, details.ipv6Address).mapNotNull(RouteEndpoint::fromLegacy)
    val known = details.savedRoutes.asSequence().map { it.endpoint }
    val endpoint = (legacy + known).firstOrNull {
        it.httpPort < 65535 && (!details.ipv6Disabled || ':' !in it.host)
    } ?: return null
    return "https://${ComputerDetails.AddressTuple(endpoint.host, endpoint.httpPort + 1)}"
}

internal fun shouldScheduleAppViewFeatureGuide(
    alreadyScheduled: Boolean,
    initialComputerStateLoaded: Boolean
): Boolean = !alreadyScheduled && initialComputerStateLoaded

internal fun shouldEnableAppViewResumeTitle(runningAppId: Int): Boolean = runningAppId != 0

internal fun restoreAppViewRoute(host: ComputerDetails, address: String?, port: Int, httpsPort: Int): HostRoute? {
    val explicit = address?.let { runCatching { RouteEndpoint(it, port) }.getOrNull() }
    val endpoint = explicit ?: host.preferredRoute ?: return null
    val known = host.knownRoutes().find { it.endpoint == endpoint } ?: HostRoute(endpoint)
    return if (explicit != null && httpsPort in 1..65535) known.copy(httpsPort = httpsPort) else known
}

internal fun authenticatedSessionRoute(host: ComputerDetails, selected: HostRoute): HostRoute {
    if (host.activeAddress != selected.endpoint.asTuple() || !host.hasTrustedRouteState(forPairing = false) ||
        host.httpsPort !in 1..65535 || selected.httpsPort == host.httpsPort) return selected
    return selected.copy(httpsPort = host.httpsPort)
}

internal fun ComputerDetails.allowsSessionRoute(route: HostRoute): Boolean =
    !(ipv6Disabled && ':' in route.endpoint.host) && knownRoutes().any { it.endpoint == route.endpoint }

internal fun ComputerDetails.refreshSessionGameFrom(details: ComputerDetails): Boolean {
    if (uuid == null || uuid != details.uuid || serverCert == null || serverCert != details.serverCert ||
        !details.hasTrustedRouteState(forPairing = false)) return false
    runningGameId = details.runningGameId
    return true
}

internal data class AppViewDisplayTarget(val endpoint: ComputerDetails.AddressTuple, val httpsPort: Int, val certificate: X509Certificate)

internal fun ComputerDetails.displayTarget(): AppViewDisplayTarget? {
    val address = activeAddress ?: return null
    val certificate = serverCert ?: return null
    return AppViewDisplayTarget(address, httpsPort, certificate)
}

internal class AppViewDisplayLookup(private val scope: CoroutineScope) {
    var target: AppViewDisplayTarget? = null
        private set
    private var job: Job? = null

    fun update(next: AppViewDisplayTarget?, fetch: suspend (AppViewDisplayTarget) -> NvHTTP.DisplayCatalog?,
               publish: (AppViewDisplayTarget, NvHTTP.DisplayCatalog) -> Unit) {
        if (next == target && (next == null || job != null)) return
        job?.cancel()
        target = next
        job = next?.let { requested ->
            scope.launch {
                val catalog = fetch(requested) ?: return@launch
                if (isActive && target == requested) publish(requested, catalog)
            }
        }
    }

    fun pause() {
        if (job?.isActive == true) {
            job?.cancel()
            job = null
        }
    }
}

internal fun restoredDisplaySelection(
    selectedId: Int?,
    previous: List<DisplayInfo>?,
    displays: List<DisplayInfo>,
    supportsVdd: Boolean
): Int? {
    if (selectedId == null) return null
    if (selectedId == VIRTUAL_DISPLAY_ID) return selectedId.takeIf { supportsVdd }
    val selected = previous?.getOrNull(selectedId) ?: return null
    return displays.indices.singleOrNull { index ->
        val display = displays[index]
        if (selected.guid.isNotBlank()) display.guid == selected.guid
        else selected.displayName.isNotBlank() && display.displayName == selected.displayName
    }
}

object DeskLibrary {
    const val NAME_EXTRA = "Name"
    const val UUID_EXTRA = "UUID"
    const val NEW_PAIR_EXTRA = "NewPair"
    const val SHOW_HIDDEN_APPS_EXTRA = "ShowHiddenApps"
    const val SELECTED_ADDRESS_EXTRA = "SelectedAddress"
    const val SELECTED_PORT_EXTRA = "SelectedPort"
    const val SELECTED_HTTPS_PORT_EXTRA = "SelectedHttpsPort"
    const val STRICT_DIRECT_EXTRA = "StrictDirect"
    internal const val VERIFIED_LAN_NETWORK_EXTRA = "VerifiedLanNetwork"
    internal const val VERIFIED_LAN_CERT_EXTRA = "VerifiedLanCert"
    internal const val RETRY_INITIAL_ROUTE_EXTRA = "RetryInitialRoute"
    internal const val INITIAL_ROUTE_CERT_EXTRA = "InitialRouteCert"
    class ComputerObject(var details: ComputerDetails) {

        override fun toString(): String {
            return details.name!!
        }
    }
    class AppObject(val app: NvApp) {
        var isRunning = false
        var isHidden = false

        override fun toString(): String {
            return app.appName
        }
    }
}
