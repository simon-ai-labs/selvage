package dev.selvage.rider

import com.intellij.notification.NotificationGroupManager
import com.intellij.notification.NotificationType
import com.intellij.openapi.actionSystem.ActionUpdateThread
import com.intellij.openapi.actionSystem.AnActionEvent
import com.intellij.openapi.project.DumbAwareAction
import com.intellij.platform.lsp.api.LspServer
import com.intellij.platform.lsp.api.LspServerManager
import org.eclipse.lsp4j.ExecuteCommandParams

/** Passes a command on to the server of the project. */
internal abstract class SelvageAction(private val command: String) : DumbAwareAction() {
    override fun getActionUpdateThread() = ActionUpdateThread.BGT

    override fun update(e: AnActionEvent) {
        e.presentation.isEnabled = servers(e).isNotEmpty()
    }

    override fun actionPerformed(e: AnActionEvent) {
        servers(e).forEach { server -> server.sendNotification { it.workspaceService.executeCommand(ExecuteCommandParams(command, emptyList())) } }
    }

    protected fun servers(e: AnActionEvent): Collection<LspServer> =
        e.project?.let { LspServerManager.getInstance(it).getServersForProvider(SelvageServerSupport::class.java) } ?: emptyList()
}

internal class RecheckAction : SelvageAction("selvage.recheck")

internal class PauseAction : SelvageAction("selvage.pause")

internal class ResumeAction : SelvageAction("selvage.resume")

/** Shows what the server has told last. */
internal class StatusAction : SelvageAction("selvage.status") {
    override fun actionPerformed(e: AnActionEvent) {
        val lines = servers(e).flatMap { (it.descriptor as SelvageServerDescriptor).states.values }.map { "${it.project}: ${it.describe()}" }
        NotificationGroupManager.getInstance().getNotificationGroup("Selvage")
            .createNotification("Selvage", lines.ifEmpty { listOf("No document of a project with rules is open. A project has to be built once.") }.joinToString("<br>"), NotificationType.INFORMATION)
            .notify(e.project)
    }
}
