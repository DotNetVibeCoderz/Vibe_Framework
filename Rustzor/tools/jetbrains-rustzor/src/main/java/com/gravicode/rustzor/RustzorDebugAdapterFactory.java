package com.gravicode.rustzor;

import com.intellij.execution.configurations.RunConfigurationOptions;
import com.intellij.execution.runners.ExecutionEnvironment;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.vfs.VirtualFile;
import com.redhat.devtools.lsp4ij.dap.DebugMode;
import com.redhat.devtools.lsp4ij.dap.LaunchConfiguration;
import com.redhat.devtools.lsp4ij.dap.descriptors.DebugAdapterDescriptor;
import com.redhat.devtools.lsp4ij.dap.descriptors.DebugAdapterDescriptorFactory;
import org.jetbrains.annotations.NotNull;

import java.util.List;

/**
 * The Rustzor debug adapter, as LSP4IJ's Debug Adapter Protocol run
 * configuration offers it. Built by Gravicode Studios, led by Kang Fadhil.
 */
public final class RustzorDebugAdapterFactory extends DebugAdapterDescriptorFactory {
    @Override
    public @NotNull DebugAdapterDescriptor createDebugAdapterDescriptor(@NotNull RunConfigurationOptions options, @NotNull ExecutionEnvironment environment) {
        return new RustzorDebugAdapterDescriptor(options, environment, getServerDefinition());
    }

    @Override
    public boolean isDebuggableFile(@NotNull VirtualFile file, @NotNull Project project) {
        return RustzorLaunch.isDebuggable(file.getName());
    }

    @Override
    public @NotNull List<LaunchConfiguration> getLaunchConfigurations() {
        return List.of(new LaunchConfiguration("rustzor-launch", "Rustzor: debug in the browser", RustzorLaunch.DEFAULT_LAUNCH, DebugMode.LAUNCH));
    }
}
