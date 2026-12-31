package dev.selvage.rider

import com.intellij.codeInsight.daemon.impl.HighlightInfo
import com.intellij.ide.plugins.PluginManagerCore
import com.intellij.ide.trustedProjects.TrustedProjects
import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.command.WriteCommandAction
import com.intellij.openapi.editor.Document
import com.intellij.openapi.extensions.PluginId
import com.intellij.openapi.fileEditor.FileDocumentManager
import com.intellij.openapi.fileEditor.FileEditorManager
import com.intellij.openapi.project.Project
import com.intellij.openapi.vfs.LocalFileSystem
import com.intellij.platform.lsp.api.LspServerManager
import com.intellij.platform.lsp.api.LspServerSupportProvider
import com.intellij.psi.PsiDocumentManager
import com.intellij.testFramework.PlatformTestUtil
import com.intellij.testFramework.fixtures.impl.CodeInsightTestFixtureImpl
import com.jetbrains.rider.test.OpenSolutionParams
import com.jetbrains.rider.test.junit5.base.IntegrationTestBase
import com.jetbrains.rider.test.junit5.extensions.TestApplicationExtension
import com.jetbrains.rider.test.facades.TestApiScopes
import com.jetbrains.rider.test.facades.application.ApplicationApiFacade
import com.jetbrains.rider.test.facades.application.RiderApplicationApiFacade
import com.jetbrains.rider.test.facades.solution.RiderSolutionApiFacade
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Tag
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.extension.ExtendWith
import java.nio.file.Files
import java.nio.file.Path
import java.time.Duration

/**
 * The plugin in Rider with its own backend, a solution and the real tool, in the way issue 379 describes: a mistake that is never saved, its input, text that is no C#, the repair, the setting of the project, trust that is taken and given, and at last a saved mistake that stops the build.
 * SELVAGE_TEST_COMMAND starts the tool, SELVAGE_TEST_PROJECT the directory of Delivery.sln, built once, with the method Outstanding of the quickstart in Code.cs.
 */
// The framework wants to know in which run of JetBrains a test takes part: in none.
@Tag("episode/LocalOnly")
@ExtendWith(TestApplicationExtension::class)
class UnsavedTextTest : IntegrationTestBase(), TestApiScopes.Application {
    override val applicationApiFacade: ApplicationApiFacade = RiderApplicationApiFacade(Duration.ofMinutes(5))
    private val directory = Path.of(System.getenv("SELVAGE_TEST_PROJECT"))
    private val solutions = RiderSolutionApiFacade()

    /** The classes of the installed plugin. This project does not compile against them. */
    private fun type(name: String): Class<*> = PluginManagerCore.getPlugin(PluginId.getId("dev.selvage"))!!.pluginClassLoader!!.loadClass("dev.selvage.rider.$name")

    private fun service(name: String): Any = ApplicationManager.getApplication().getService(type(name))

    /** What the editor marks. In a test the IDE does not start this pass by itself after an edit or an answer of the server, so it is started here. */
    private fun refutation(project: Project, document: Document): HighlightInfo? {
        val editor = FileEditorManager.getInstance(project).selectedTextEditor!!
        val file = PsiDocumentManager.getInstance(project).getPsiFile(document)!!
        PsiDocumentManager.getInstance(project).commitAllDocuments()
        return CodeInsightTestFixtureImpl.instantiateAndRun(file, editor, IntArray(0), true).firstOrNull { it.description?.contains("Outstanding is refuted") == true }
    }

    private fun waitFor(what: String, state: () -> Any?, test: () -> Boolean) {
        repeat(200) {
            PlatformTestUtil.dispatchAllEventsInIdeEventQueue()
            if (test()) return
            Thread.sleep(100)
        }
        throw AssertionError("Rider does not show: $what. ${state()}")
    }

    /** What only a build says: its exit code and all its output. */
    private fun build(): Pair<Int, String> {
        val process = ProcessBuilder(System.getenv("SELVAGE_TEST_COMMAND").substringBefore(' '), "build", "-tl:off", "--disable-build-servers", "Delivery.csproj")
            .directory(directory.toFile()).redirectErrorStream(true).start()
        val output = process.inputStream.bufferedReader().readText()
        return process.waitFor() to output
    }

    @Test
    fun aMistakeIsShownWithItsInputAndTakenBack() {
        val settings = service("SelvageSettings")
        val values = settings.javaClass.getMethod("getState").invoke(settings)
        values.javaClass.getMethod("setCommand", String::class.java).invoke(values, System.getenv("SELVAGE_TEST_COMMAND"))
        val path = directory.resolve("Code.cs")
        val saved = Files.readString(path)
        val project = solutions.openSolution(directory.resolve("Delivery.sln"), OpenSolutionParams().apply { waitForCaches = false; restoreNuGetPackages = false })
        try {
            assertTrue(TrustedProjects.isProjectTrusted(project))
            val file = LocalFileSystem.getInstance().refreshAndFindFileByNioFile(path)!!
            val document = FileDocumentManager.getInstance().getDocument(file)!!
            FileEditorManager.getInstance(project).openFile(file, true)
            val servers = { LspServerManager.getInstance(project).getServersForProvider(type("SelvageServerSupport").asSubclass(LspServerSupportProvider::class.java)).map { "${it.state} ${it.descriptor.javaClass.getMethod("getStates").invoke(it.descriptor)}" } }
            val right = "return total > paid ? checked(total - paid) : 0L;"
            val broken = "return checked(total - paid);"
            val replace = { from: String, to: String ->
                assertTrue(document.text.contains(from))
                WriteCommandAction.runWriteCommandAction(project) { document.setText(document.text.replace(from, to)) }
            }
            // The server watches selvage.config through Rider. A test has to tell Rider that a file was changed by another program.
            val configure = { text: String? ->
                val config = directory.resolve("selvage.config")
                if (text == null) Files.deleteIfExists(config) else Files.writeString(config, text)
                LocalFileSystem.getInstance().refreshAndFindFileByNioFile(directory)!!.refresh(false, true)
            }
            replace(right, broken)
            waitFor("the refutation", servers) { refutation(project, document) != null }
            val shown = refutation(project, document)!!
            println("SHOWN ${shown.severity} ${document.getLineNumber(shown.startOffset) + 1} ${shown.description} ${servers()}")
            assertTrue(shown.description.contains("total = 0, paid = 1"), shown.description)

            val invalid = "return checked(total - ;"
            replace(broken, invalid)
            waitFor("that the text does not compile", servers) { refutation(project, document) == null && servers().single().contains("state=Incomplete") }
            replace(invalid, right)
            waitFor("the proof", { servers() + listOf("REF " + refutation(project, document), document.text.lines().getOrNull(11), "N " + servers().size) }) { refutation(project, document) == null && servers().single().contains("rules=1, proven=1") }
            println("REPAIRED ${servers()}")

            replace(right, broken)
            waitFor("the second refutation", servers) { refutation(project, document) != null }
            configure("""{"liveVerification":false}""")
            waitFor("that the project switched it off", servers) { refutation(project, document) == null && servers().single().contains("state=Off") }
            configure("""{"liveVerification":"no"}""")
            waitFor("that the setting is wrong", servers) { servers().single().contains("SEL4031") }
            configure(null)
            waitFor("the refutation of the text at hand", servers) { refutation(project, document) != null }
            println("SETTINGS ${servers()}")
            assertEquals(saved, Files.readString(path), "The file on the disk was written.")

            TrustedProjects.setProjectTrusted(project, false)
            waitFor("that the trust was taken back", servers) { servers().isEmpty() && refutation(project, document) == null }
            // Rider saves a file when it is closed.
            FileEditorManager.getInstance(project).closeFile(file)
            FileEditorManager.getInstance(project).openFile(file, true)
            assertTrue(servers().isEmpty(), "A file was opened without trust, and the server started.")
            TrustedProjects.setProjectTrusted(project, true)
            waitFor("the refutation after the trust was given", servers) { refutation(project, document) != null }
            println("TRUST ${servers()}")

            WriteCommandAction.runWriteCommandAction(project) { FileDocumentManager.getInstance().saveDocument(document) }
            val (stopped, why) = build()
            assertTrue(stopped != 0 && why.contains(Regex("Code\\.cs\\(\\d+,\\d+\\): error SEL2001: .*total = 0, paid = 1")), why)
            replace(broken, right)
            WriteCommandAction.runWriteCommandAction(project) { FileDocumentManager.getInstance().saveDocument(document) }
            val (passed, output) = build()
            assertEquals(0, passed, output)
            println("BUILT")
        } finally {
            solutions.closeSolution()
            // Rider saves what is open when it closes.
            Files.writeString(path, saved)
            Files.deleteIfExists(directory.resolve("selvage.config"))
        }
    }
}
