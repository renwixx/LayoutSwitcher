using System.Net.Http;
using System.Text.Json;

namespace Switcher.Services {
	public enum UpdateCheckStatus {
		UpToDate,
		UpdateAvailable,
		Error
	}

	public readonly record struct UpdateCheckResult(
		UpdateCheckStatus Status,
		string? LatestVersion,
		string? ReleaseUrl,
		string? ErrorMessage = null
	);

	public static class UpdateService {
		private const string LatestReleaseApiUrl = "https://api.github.com/repos/renwixx/LayoutSwitcher/releases/latest";

		private static readonly HttpClient Client = CreateClient();

		private static HttpClient CreateClient() {
			var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
			client.DefaultRequestHeaders.UserAgent.ParseAdd("Switcher/1.0");
			client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
			return client;
		}

		public static async Task<UpdateCheckResult> CheckLatestAsync(Version currentVersion, CancellationToken cancellationToken = default) {
			try {
				using var response = await Client.GetAsync(LatestReleaseApiUrl, cancellationToken);
				if (!response.IsSuccessStatusCode)
					return new UpdateCheckResult(UpdateCheckStatus.Error, null, null, $"HTTP {(int)response.StatusCode}");

				string json = await response.Content.ReadAsStringAsync(cancellationToken);
				return ParseLatestRelease(json, currentVersion);
			} catch (Exception ex) {
				LogService.Warn($"Update check failed: {ex.Message}");
				return new UpdateCheckResult(UpdateCheckStatus.Error, null, null, ex.Message);
			}
		}

		internal static UpdateCheckResult ParseLatestRelease(string json, Version currentVersion) {
			try {
				using var doc = JsonDocument.Parse(json);
				var root = doc.RootElement;
				string? tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() : null;
				string? url = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() : null;

				if (!TryParseSemVer(tag, out Version? latest) || latest == null)
					return new UpdateCheckResult(UpdateCheckStatus.Error, null, null, "Invalid release version");

				var normalizedCurrent = NormalizeVersion(currentVersion);
				if (latest > normalizedCurrent)
					return new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, latest.ToString(3), url);

				return new UpdateCheckResult(UpdateCheckStatus.UpToDate, latest.ToString(3), url);
			} catch (Exception ex) {
				return new UpdateCheckResult(UpdateCheckStatus.Error, null, null, ex.Message);
			}
		}

		internal static bool TryParseSemVer(string? raw, out Version? version) {
			version = null;
			if (string.IsNullOrWhiteSpace(raw))
				return false;

			string clean = raw.Trim().TrimStart('v', 'V');
			int dash = clean.IndexOf('-');
			if (dash >= 0)
				clean = clean[..dash];
			int plus = clean.IndexOf('+');
			if (plus >= 0)
				clean = clean[..plus];

			if (!Version.TryParse(clean, out Version? parsed))
				return false;

			version = NormalizeVersion(parsed);
			return true;
		}

		private static Version NormalizeVersion(Version v) =>
			new(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));
	}
}
