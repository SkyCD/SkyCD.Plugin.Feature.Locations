using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.Locations.Views;
using SkyCD.SDK.Capabilities.Configuration;

namespace SkyCD.Plugin.Feature.Locations.Configuration;

internal sealed class LocationConfigurationPage(LocationsPlugin plugin) : IPluginConfigurationPage
{
    public string Title => plugin.ConfigurationTitle;
    public int Order => -50;
    public Task OpenAsync(CancellationToken cancellationToken = default) => plugin.OpenConfigurationAsync(cancellationToken);

    public Task<IPluginConfigurationPageInstance> CreatePageAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IPluginConfigurationPageInstance>(new Instance(plugin));
    }

    private sealed class Instance(LocationsPlugin plugin) : IPluginConfigurationPageInstance
    {
        private readonly LocationOptionsDraft draft = plugin.CreateConfigurationDraft();
        private LocationsManagerViewModel? viewModel;
        private LocationsView? view;
        private LocationsManagerViewModel ViewModel => viewModel ??= new LocationsManagerViewModel(draft, plugin.AskDeleteAsync);
        public object Content => view ??= plugin.CreateConfigurationView(ViewModel);
        public bool IsChanged => draft.IsChanged;
        public Task<bool> ValidateAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(ViewModel.ApplyPreparedLocationEdits(draft.Validate) is null);
        }
        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var error = ViewModel.ApplyPreparedLocationEdits(draft.Apply);
            if (error is not null) throw new InvalidOperationException(error);
            plugin.ConfigurationCommitted();
            return Task.CompletedTask;
        }
    }
}
