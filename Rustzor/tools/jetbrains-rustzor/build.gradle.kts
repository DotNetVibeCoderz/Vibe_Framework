// Rustzor for JetBrains Rider and IntelliJ IDEA: debug a Rustzor app's C# in the
// browser through LSP4IJ's Debug Adapter Protocol client, with `rustzor dap` as
// the debug adapter. Built by Gravicode Studios, led by Kang Fadhil.
//
//   gradle buildPlugin      -> build/distributions/rustzor-jetbrains-<version>.zip
//   gradle test             -> the factory, the command line and the launch parameters
//   gradle verifyPlugin     -> JetBrains' plugin verifier against Rider and IntelliJ IDEA
import org.jetbrains.intellij.platform.gradle.IntelliJPlatformType

plugins {
    java
    id("org.jetbrains.intellij.platform") version "2.20.1"
}

group = "com.gravicode.rustzor"
version = "0.1.1"

java {
    toolchain { languageVersion = JavaLanguageVersion.of(21) }
}

repositories {
    mavenCentral()
    intellijPlatform { defaultRepositories() }
}

dependencies {
    intellijPlatform {
        intellijIdea("2025.3")
        plugin("com.redhat.devtools.lsp4ij:0.30.2")
        testFramework(org.jetbrains.intellij.platform.gradle.TestFrameworkType.Platform)
    }
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.opentest4j:opentest4j:1.3.0")
}

intellijPlatform {
    // No forms or @NotNull checks to weave in; and it needs a JDK layout some vendors lack.
    instrumentCode = false
    pluginConfiguration {
        id = "com.gravicode.rustzor"
        name = "Rustzor"
        version = project.version.toString()
        changeNotes = """
            <p><b>0.1.1</b>: the first version published from the build (gradle publishPlugin); no change in behaviour.</p>
            <p><b>0.1.0</b>: a Rustzor server for LSP4IJ's Debug Adapter Protocol support: rustzor dap over stdio,
            ready at once, with the project folder filled into the launch configuration.</p>
        """.trimIndent()
        ideaVersion {
            sinceBuild = "242"
            untilBuild = provider { null }
        }
    }
    // gradle publishPlugin, with the JetBrains Marketplace token in PUBLISH_TOKEN.
    publishing {
        token = providers.environmentVariable("PUBLISH_TOKEN")
    }
    pluginVerification {
        ides {
            create(IntelliJPlatformType.Rider, "2026.3")
            create(IntelliJPlatformType.IntellijIdea, "2025.3")
        }
    }
}
