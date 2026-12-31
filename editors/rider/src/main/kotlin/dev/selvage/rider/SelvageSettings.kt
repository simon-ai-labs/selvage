package dev.selvage.rider

import com.intellij.openapi.components.PersistentStateComponent
import com.intellij.openapi.components.State
import com.intellij.openapi.components.Storage
import com.intellij.openapi.components.service
import com.intellij.openapi.options.BoundConfigurable
import com.intellij.openapi.ui.DialogPanel
import com.intellij.ui.dsl.builder.bindText
import com.intellij.ui.dsl.builder.columns
import com.intellij.ui.dsl.builder.panel
import com.intellij.util.execution.ParametersListUtil

/** How the tool is started. It is a setting of the user: a solution cannot name the program that runs. */
@State(name = "Selvage", storages = [Storage("selvage.xml")])
internal class SelvageSettings : PersistentStateComponent<SelvageSettings.Values> {
    data class Values(var command: String = DEFAULT)

    private var values = Values()

    override fun getState() = values

    override fun loadState(state: Values) {
        values = state
    }

    fun command(): List<String> = ParametersListUtil.parse(values.command.ifBlank { DEFAULT })

    companion object {
        const val DEFAULT = "dotnet selvage"
        val instance: SelvageSettings get() = service()
    }
}

internal class SelvageConfigurable : BoundConfigurable("Selvage") {
    override fun createPanel(): DialogPanel = panel {
        row("Command:") {
            textField().columns(50).bindText(SelvageSettings.instance.state::command)
                .comment("'dotnet selvage' takes the local tool of the repository, 'selvage' a global one. To switch the verification of edits off for a project, set liveVerification to false in its selvage.config.")
        }
    }
}
