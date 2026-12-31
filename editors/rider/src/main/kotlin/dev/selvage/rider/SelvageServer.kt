package dev.selvage.rider

import com.intellij.execution.configurations.GeneralCommandLine
import com.intellij.ide.trustedProjects.TrustedProjects
import com.intellij.ide.trustedProjects.TrustedProjectsListener
import com.intellij.openapi.project.Project
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.platform.lsp.api.Lsp4jClient
import com.intellij.platform.lsp.api.LspServer
import com.intellij.platform.lsp.api.LspServerManager
import com.intellij.platform.lsp.api.LspServerNotificationsHandler
import com.intellij.platform.lsp.api.LspServerSupportProvider
import com.intellij.platform.lsp.api.ProjectWideLspServerDescriptor
import com.intellij.platform.lsp.api.lsWidget.LspServerWidgetItem
import com.intellij.icons.AllIcons
import org.eclipse.lsp4j.jsonrpc.services.JsonNotification
import java.util.concurrent.ConcurrentHashMap

/** The state of a project as `selvage lsp` tells it: LiveState in src/Selvage.Cli/Lsp/LspServer.cs. */
data class SelvageStatus(val project: String = "", val state: String = "", val text: String? = null, val rules: Int = 0, val proven: Int = 0) {
    /** "proven" is said only if every rule is, and only about the text at hand. */
    fun describe(): String = when {
        state != "Judged" -> state.lowercase() + if (text.isNullOrEmpty()) "" else " ($text)"
        proven == rules -> "$proven proven for this text"
        else -> "$proven of $rules proven for this text"
    }
}

/** Starts the server with the first C# file. It decides nothing about a rule. */
internal class SelvageServerSupport : LspServerSupportProvider {
    override fun fileOpened(project: Project, file: VirtualFile, serverStarter: LspServerSupportProvider.LspServerStarter) {
        // The verification runs the code of the project, so nothing is even started before the user trusts it.
        if (file.extension == "cs" && TrustedProjects.isProjectTrusted(project)) {
            serverStarter.ensureServerStarted(SelvageServerDescriptor(project))
        }
    }

    override fun createLspServerWidgetItem(lspServer: LspServer, currentFile: VirtualFile?): LspServerWidgetItem =
        object : LspServerWidgetItem(lspServer, currentFile, AllIcons.General.InspectionsEye, SelvageConfigurable::class.java) {
            override val versionPostfix: String
                get() = (lspServer.descriptor as SelvageServerDescriptor).states.values.joinToString("", limit = 1) { ": " + it.describe() }
        }
}

/** Follows the trust while the project is open: the server runs with it and ends without it. */
internal class SelvageTrust : TrustedProjectsListener {
    override fun onProjectTrusted(project: Project) = LspServerManager.getInstance(project).startServersIfNeeded(SelvageServerSupport::class.java)

    override fun onProjectUntrusted(project: Project) = LspServerManager.getInstance(project).stopServers(SelvageServerSupport::class.java)
}

internal class SelvageServerDescriptor(project: Project) : ProjectWideLspServerDescriptor(project, "Selvage") {
    val states = ConcurrentHashMap<String, SelvageStatus>()

    override fun isSupportedFile(file: VirtualFile) = file.extension == "cs"

    override fun createCommandLine(): GeneralCommandLine =
        GeneralCommandLine(SelvageSettings.instance.command() + listOf("lsp", "--stdio")).withWorkDirectory(project.basePath)

    override fun createInitializationOptions(): Any = mapOf("trusted" to TrustedProjects.isProjectTrusted(project))

    override fun createLsp4jClient(handler: LspServerNotificationsHandler): Lsp4jClient = SelvageClient(handler, states)
}

internal class SelvageClient(handler: LspServerNotificationsHandler, private val states: MutableMap<String, SelvageStatus>) : Lsp4jClient(handler) {
    @Suppress("unused")
    @JsonNotification("selvage/status")
    fun status(status: SelvageStatus) {
        states[status.project] = status
    }
}
