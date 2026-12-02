package com.gravicode.rustzor;

import com.google.gson.Gson;
import com.intellij.execution.ExecutionException;
import com.intellij.execution.configurations.GeneralCommandLine;
import com.intellij.execution.configurations.RunConfigurationOptions;
import com.intellij.execution.process.ProcessHandler;
import com.intellij.execution.runners.ExecutionEnvironment;
import com.intellij.openapi.fileTypes.FileType;
import com.intellij.openapi.fileTypes.PlainTextFileType;
import com.redhat.devtools.lsp4ij.dap.configurations.DAPRunConfigurationOptions;
import com.redhat.devtools.lsp4ij.dap.definitions.DebugAdapterServerDefinition;
import com.redhat.devtools.lsp4ij.dap.DebugMode;
import com.redhat.devtools.lsp4ij.dap.descriptors.DebugAdapterDescriptor;
import com.redhat.devtools.lsp4ij.dap.configurations.extractors.NetworkAddressExtractor;
import com.redhat.devtools.lsp4ij.dap.descriptors.ServerReadyConfig;
import org.jetbrains.annotations.NotNull;

import java.util.HashMap;
import java.util.Map;

/** Starts {@code rustzor dap} over stdin and stdout, and gives it the launch arguments. */
public final class RustzorDebugAdapterDescriptor extends DebugAdapterDescriptor {
    public RustzorDebugAdapterDescriptor(@NotNull RunConfigurationOptions options, @NotNull ExecutionEnvironment environment,
                                         DebugAdapterServerDefinition definition) {
        super(options, environment, definition);
    }

    @Override
    public @NotNull ProcessHandler startServer() throws ExecutionException {
        var command = RustzorLaunch.command(System.getenv(), System.getProperty("user.home"));
        var line = new GeneralCommandLine(command).withParentEnvironmentType(GeneralCommandLine.ParentEnvironmentType.CONSOLE);
        var folder = environment.getProject().getBasePath();
        if (folder != null) {
            line.setWorkDirectory(folder);
        }
        return startServer(line);
    }

    @SuppressWarnings("unchecked")
    @Override
    public @NotNull Map<String, Object> getDapParameters() {
        var json = options instanceof DAPRunConfigurationOptions dap ? dap.getDapParameters() : null;
        var params = RustzorLaunch.parameters(json, environment.getProject().getBasePath());
        return new HashMap<>(new Gson().fromJson(params, Map.class));
    }

    /**
     * Ready at once: it speaks over stdin and stdout, so there is no port to wait
     * for, no log line and no timeout. With a timeout LSP4IJ waits for the
     * process to be reported started, which happens only after this answers;
     * a run configuration's own wait strategy would wait for ever.
     */
    @Override
    public @NotNull ServerReadyConfig getServerReadyConfig(@NotNull DebugMode mode) {
        return new ServerReadyConfig((NetworkAddressExtractor) null);
    }

    @Override
    public @NotNull FileType getFileType() {
        return PlainTextFileType.INSTANCE;
    }
}
