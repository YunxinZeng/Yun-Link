"""Wire AndroidDesk panels into V+ sessions. Keep stream, lifecycle and input ownership in Game."""
def adapt_session(v,patch):
    game=v/'Game.kt'
    source=game.read_text('utf8')
    def block(start,end):
        i=source.index(start)
        return source[i:source.index(end,i)]
    patch(game,
      ('        val config = StreamConfiguration.Builder()', '''        DeskVideo.request(prefConfig,chosenFrameRate)
        val config = StreamConfiguration.Builder()'''),
      ('import com.limelight.gamemenu.GameMenu\n',''),
      ('    private var activeGameMenu: GameMenu? = null','    private val deskControls by lazy { DeskOverlay(this) }'),
      ('        activeGameMenu?.isShowing() == true || Dialog.hasVisibleDialog()', '        deskControls.showing || Dialog.hasVisibleDialog()'),
      (block('    fun showPerformanceOverlayMenu()', '        return when (crownSessionController.backKeyMenuMode)'),'''    fun showPerformanceOverlayMenu(): Boolean =
        showGameMenuDialog(null, page = DeskPanel.PERFORMANCE)

    internal fun reopenCrownGameMenu(device: GameInputDevice?): Boolean =
        showGameMenuDialog(device, page = DeskPanel.CROWN)

    private fun showGameMenuInternal(device: GameInputDevice?, openedFromUsbShortcut: Boolean): Boolean {
        if (isApplyingDisplaySettings) return true
'''),
      (block('    private fun showGameMenuDialog(', '    override fun showGameMenuFromUsb('),'''    private fun showGameMenuDialog(
        device: GameInputDevice?,
        openedFromUsbShortcut: Boolean = false,
        page: DeskPanel = DeskPanel.MAIN
    ): Boolean {
        if (destroying || isFinishing || isDestroyed || isApplyingDisplaySettings) return false
        val connection = conn ?: return false
        if (deskControls.showing) {
            deskControls.route(page)
            return true
        }
        suspendAbsoluteMouseLock()
        performanceOverlayManager?.cancelOverlayInteraction()
        val shown = deskControls.open(getBitrateCardController(connection), page, device) {
            if (!destroying && !isFinishing) updateKeyboardInterception()
            if (::controllerHandler.isInitialized) controllerHandler.onExternalGameMenuDismissed()
            device?.onGameMenuDismissed()
        }
        if (shown) {
            updateKeyboardInterception()
            if (!openedFromUsbShortcut && ::controllerHandler.isInitialized) controllerHandler.onExternalGameMenuOpened()
        }
        return shown
    }

'''),
      (block('        // 特殊按键导入', '    override fun dispatchUsbControllerMenuKey'),'''        deskControls.onResult(requestCode,resultCode,data)
    }

'''),
      (block('        val menu = activeGameMenu ?: return false','    override fun dispatchUsbControllerMenuAxes'),'''        return deskControls.key(event)
    }

'''),
      (block('        val menu = activeGameMenu ?: return false\n        if (!menu.dispatchControllerAxes','    override fun releaseControllerMenuAxisSource'),'''        return deskControls.axes(ControllerHandler.usbGameMenuAxisSourceId(controllerId),
            listOf(leftStickX to leftStickY, rightStickX to rightStickY))
    }

'''),
      ('        activeGameMenu?.releaseControllerAxisSource(sourceId)','        deskControls.release(sourceId)'),
      ('            connectionCallbackHandler.connectionStarted()', '''            connectionCallbackHandler.connectionStarted()
            activeStreamView?.post { activeStreamView?.let { DeskVideo.surface(it.width,it.height) } }'''),
      ('            decoderRenderer?.onResolutionChanged(alignedWidth, alignedHeight)', '''            DeskVideo.host(alignedWidth,alignedHeight)
            decoderRenderer?.onResolutionChanged(alignedWidth, alignedHeight)'''))
    import re
    s,n=re.subn(r'activeGameMenu\?\.dismiss\(\)\s+activeGameMenu = null','deskControls.dismiss()',game.read_text('utf8'))
    assert n==3 and 'activeGameMenu' not in s and 'GameMenu(this' not in s
    game.write_text(s,'utf8',newline='\n')
    patch(v/'nvstream/NvConnection.kt',
        ('        return MoonBridge.startConnection(','''        com.limelight.DeskVideo.negotiated(context.negotiatedWidth,context.negotiatedHeight)
        return MoonBridge.startConnection('''))
    patch(v/'ResolutionSwitchController.kt',
        ('        onPresented(attempt.width, attempt.height)','''        DeskVideo.presented(attempt.width,attempt.height)
        onPresented(attempt.width, attempt.height)'''))
    patch(v/'binding/video/MediaCodecDecoderRenderer.kt',
        ('        if (!stableOutputFormatTracker.record(format)) return','''        if (!stableOutputFormatTracker.record(format)) return
        com.limelight.DeskVideo.decoded(format)'''))
    # Only the data migration and selected-item accessors are needed, no Preference instances.
    metrics=v/'preferences/PerfOverlayDisplayItemsPreference.kt'
    src=metrics.read_text('utf8')
    store=src.split('    companion object {',1)[1].rstrip().removesuffix('}').rstrip()
    metrics.write_text("""// GPL-3.0-only | V+ 94bcac94, non-visual storage methods only
package com.limelight.preferences
import android.content.Context
import androidx.preference.PreferenceManager
import com.limelight.utils.UiHelper
object PerfOverlayDisplayItemsPreference {"""+store+'\n','utf8')
    gyro=v/'gamemenu/GyroCardController.kt'
    body=gyro.read_text('utf8')
    patch(gyro,(body[body.index('    fun showActivationKeySheet()'):body.index('    fun previewSensitivity(')],'''    fun activationChoices() = activationKeyLabels.mapValues { game.getString(it.value) }
    fun selectActivation(key:Int) {
        val label=activationKeyLabels[key] ?: return
        game.controllerHandler.setGyroActivationKey(key)
        game.prefConfig.writePreferences(game)
        state=state.copy(activationKeyLabel=game.getString(label))
        emitState()
    }
    // Kept for source compatibility with the uninstantiated upstream menu type.
    fun showActivationKeySheet(): Dialog =
        com.limelight.DeskSheet(game,"激活方式").choices(activationChoices(),game.prefConfig.gyroActivationKeyCode,choose=::selectActivation).also { it.show() }

'''))

    # Reuse only the QR codec, data conversion and merge policy. No upstream menu instances.
    menu=(v/'gamemenu/GameMenu.kt').read_text('utf8')
    def extract(start,end):
        a=menu.index(start)
        return menu[a:menu.index(end,a)]
    merge=extract('    private fun applySpecialKeyPack(', '        if (!CustomKeyRepository.save(game, existing))')
    merge=merge.replace('private fun applySpecialKeyPack','fun merged').replace('strategy: Int) {','strategy: Int):List<CustomKeyData> {').replace('getSavedCustomKeys()', 'CustomKeyRepository.load(game)')
    imports='\n'.join(line for line in menu.splitlines() if line.startswith('import com.google.zxing'))
    constants='\n'.join(line.strip().replace('private const','const') for line in menu.splitlines() if line.strip().startswith('private const val SPECIAL_KEY_') and ('IMPORT_' in line or 'QR_SIZE' in line))
    (v/'DeskKeyCodec.kt').write_text("""// GPL-3.0-only | V+ 94bcac94 special key conversion routines
package com.limelight
import android.graphics.*
import android.net.Uri
import com.limelight.gamemenu.*
"""+imports+"""
internal class DeskKeyCodec(private val game:Game){
    companion object {
"""+constants+"\n    }\n"+merge+"        return existing\n    }\n"+
        extract('    private fun decodeQrTextFromUri(', '    private fun showSpecialKeyPasteDialog(').replace('private fun','fun')+
        extract('    private fun specialKeyPackFor(', '    private fun showSpecialKeyQrDialog(').replace('private fun','fun').replace('getString(', 'game.getString(')+
        extract('    private fun createSpecialKeyQrBitmap(', '    private fun shareSpecialKeyQrImage(').replace('private fun','fun')+'}\n','utf8')

    # Keep the session guard, capture authorization, layout compilation, reflow and DB transaction.
    # Discard every upstream composable and dialog before generating the product source set.
    crown=v/'gamemenu/CrownAiLayoutSheet.kt'
    s=crown.read_text('utf8')
    head=s[:s.index('    @OptIn(ExperimentalLayoutApi::class)')]
    session=head[:head.index('    fun show(): Dialog')] + """    fun show(): Dialog {
        val owner=androidx.activity.ComponentDialog(game,android.R.style.Theme_Material_Light_Dialog_NoActionBar)
        dialog=owner
        game.lifecycle.addObserver(this)
        com.limelight.DeskCrown.attach(owner,game,this)
        owner.show()
        return owner
    }
""" + head[head.index('    fun start()'):] +s[s.index('    private data class Viewport('):]
    session='\n'.join(line for line in session.splitlines() if not (
        line.startswith('import androidx.compose.') and '.runtime.' not in line or 'import com.limelight.utils.AppActionSheet' in line))
    for field in ('enum class Step','var step ','var error ','var frame ','var showFrame ','var viewport ','var draft ','var elements ','var gameName ','var bindingIndex ','var rememberCapture ','var authorized ','var rememberGame ','var editingName ','val host ','val onUseExisting:', 'data class Viewport','fun allowCapture(', 'fun revokeCapture(', 'fun generate(', 'fun save(', 'fun editBinding(', 'fun openBinding('):
        session=session.replace('private '+field, 'internal '+field)
    crown.write_text('// GPL-3.0-only | V+ draft logic. AndroidDesk owns the contents.\n'+session+'\n','utf8')
