using AngleSharp.Dom;
using Microsoft.Playwright;
using OfficeIMO.Markdown;
using OfficeIMO.Markdown.Html;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace HtmlTinkerX;

public static partial class HtmlCrawler {
    /// <summary>
    /// Crawls a site starting from the supplied URL.
    /// </summary>
    /// <param name="startUrl">URL to begin crawling from.</param>
    /// <param name="options">Crawler options.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A crawl result containing pages and extracted content.</returns>
    public static async Task<HtmlCrawlResult> CrawlAsync(string startUrl, HtmlCrawlOptions? options = null, CancellationToken cancellationToken = default) {
        if (startUrl == null) {
            throw new ArgumentNullException(nameof(startUrl));
        }

        if (!Uri.TryCreate(startUrl, UriKind.Absolute, out Uri? startUri) ||
            (startUri.Scheme != Uri.UriSchemeHttp && startUri.Scheme != Uri.UriSchemeHttps)) {
            throw new ArgumentException("The start URL must be an absolute http or https URL.", nameof(startUrl));
        }

        HtmlCrawlOptions resolvedOptions = options?.Clone() ?? new HtmlCrawlOptions();
        HtmlCrawlScenarios.Apply(resolvedOptions, resolvedOptions.Scenario);
        IReadOnlyDictionary<string, HtmlCrawlJsonSchemaField> structuredSchema = await LoadStructuredSchemaAsync(resolvedOptions, cancellationToken).ConfigureAwait(false);
        if (!resolvedOptions.IsScenarioOptionExplicit(nameof(HtmlCrawlOptions.IncludeStructuredJson))
            && (structuredSchema.Count > 0 || resolvedOptions.StructuredJsonPreset != HtmlCrawlStructuredJsonPreset.None)) {
            resolvedOptions.IncludeStructuredJson = true;
        }
        IReadOnlyList<HtmlCrawlProfile> customProfiles = string.IsNullOrWhiteSpace(resolvedOptions.ProfilePath)
            ? Array.Empty<HtmlCrawlProfile>()
            : await HtmlCrawlProfiles.LoadFromPathAsync(resolvedOptions.ProfilePath!, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(resolvedOptions.ProfileName) && HtmlCrawlProfiles.ResolveByName(resolvedOptions.ProfileName, customProfiles) == null) {
            string availableProfiles = string.Join(", ", HtmlCrawlProfiles.GetNames(customProfiles));
            throw new ArgumentException($"Unknown crawl profile '{resolvedOptions.ProfileName}'. Available profiles: {availableProfiles}.", nameof(HtmlCrawlOptions.ProfileName));
        }

        ProfileSelectionDecision profileDecision = ResolveInitialProfileDecision(resolvedOptions.ProfileName, startUri, resolvedOptions.AutoProfile, customProfiles);
        HtmlCrawlProfile? appliedProfile = profileDecision.Profile;
        if (appliedProfile != null) {
            HtmlCrawlProfiles.Apply(resolvedOptions, appliedProfile);
        }
        ValidateOptions(resolvedOptions);
        resolvedOptions.PageResponseBudget = resolvedOptions.MaximumTotalPageResponseBytes is long pageLimit
            ? new HtmlCrawlResponseBudget(nameof(HtmlCrawlOptions.MaximumTotalPageResponseBytes), pageLimit) : null;
        resolvedOptions.AssetResponseBudget = resolvedOptions.MaximumTotalAssetResponseBytes is long assetLimit
            ? new HtmlCrawlResponseBudget(nameof(HtmlCrawlOptions.MaximumTotalAssetResponseBytes), assetLimit) : null;
        resolvedOptions.CrawlOrigin = startUri;
        Dictionary<string, HtmlCrawlPage> refreshPages = await LoadRefreshPagesAsync(startUri, resolvedOptions, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(resolvedOptions.RefreshPath)) resolvedOptions.CacheResponses = true;

        CrawlRenderSession? renderSession = null;
        CrawlCheckpointWriter? checkpointWriter = null;
        CrawlPrefetchWindow? prefetchWindow = null;
        HtmlHostRequestGate? requestGate = null;
        SemaphoreSlim? robotsAccess = null;
        async Task<HtmlBrowserSession> GetRenderSessionAsync() {
            renderSession ??= await CreateRenderSessionAsync(resolvedOptions, startUri, cancellationToken).ConfigureAwait(false);
            return renderSession.Session;
        }
        try {
            string persistencePath = !string.IsNullOrWhiteSpace(resolvedOptions.OutputPath)
                ? resolvedOptions.OutputPath! : resolvedOptions.ResumePath ?? string.Empty;
            bool persistSnapshots = !string.IsNullOrWhiteSpace(persistencePath);
            if (persistSnapshots) checkpointWriter = new CrawlCheckpointWriter(persistencePath, resolvedOptions.RetainPageContent);
            HtmlCrawlResult result;
            if (!string.IsNullOrWhiteSpace(resolvedOptions.ResumePath)) {
                result = await LoadResultAsync(resolvedOptions.ResumePath!, cancellationToken, resolvedOptions.RetainPageContent).ConfigureAwait(false);
                if (!string.Equals(result.StartUrl, startUri.AbsoluteUri, StringComparison.Ordinal)) {
                    throw new InvalidOperationException($"Resume data was created for '{result.StartUrl}', but the current crawl starts from '{startUri.AbsoluteUri}'.");
                }
            } else {
                result = new HtmlCrawlResult {
                    StartUrl = startUri.AbsoluteUri,
                    AppliedScenario = resolvedOptions.Scenario,
                    AppliedProfileName = appliedProfile?.Name,
                    AppliedProfileReasonCode = profileDecision.ReasonCode,
                    AppliedProfileReason = profileDecision.Reason,
                    RenderEnabled = resolvedOptions.Render,
                    AutoRenderEnabled = resolvedOptions.AutoRender,
                    HiddenContentMode = resolvedOptions.HiddenContentMode,
                    MarkdownProfile = resolvedOptions.MarkdownProfile,
                    MarkdownImageMode = resolvedOptions.MarkdownImageMode,
                    ListingCardMetadataMode = resolvedOptions.ListingCardMetadataMode,
                    Started = DateTimeOffset.UtcNow
                };
            }

            if (string.IsNullOrWhiteSpace(result.AppliedProfileName) && appliedProfile != null) {
                result.AppliedProfileName = appliedProfile.Name;
            }
            if (result.AppliedScenario == HtmlCrawlScenario.Custom && resolvedOptions.Scenario != HtmlCrawlScenario.Custom) {
                result.AppliedScenario = resolvedOptions.Scenario;
            }
            if (result.AppliedProfileReasonCode == HtmlCrawlProfileSelectionReasonCode.None && profileDecision.ReasonCode != HtmlCrawlProfileSelectionReasonCode.None) {
                result.AppliedProfileReasonCode = profileDecision.ReasonCode;
            }
            if (string.IsNullOrWhiteSpace(result.AppliedProfileReason) && !string.IsNullOrWhiteSpace(profileDecision.Reason)) {
                result.AppliedProfileReason = profileDecision.Reason;
            }
            result.RenderEnabled = resolvedOptions.Render;
            result.AutoRenderEnabled = resolvedOptions.AutoRender;
            result.HiddenContentMode = resolvedOptions.HiddenContentMode;
            result.MarkdownProfile = resolvedOptions.MarkdownProfile;
            result.MarkdownImageMode = resolvedOptions.MarkdownImageMode;
            result.ListingCardMetadataMode = resolvedOptions.ListingCardMetadataMode;

            Queue<CrawlRequest> pending = new();
            HashSet<string> queued = new(StringComparer.Ordinal);
            HashSet<string> visited = new(StringComparer.Ordinal);
            Dictionary<string, RobotsDocument?> robotsCache = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> contentFingerprints = new(StringComparer.OrdinalIgnoreCase);
            HashSet<string> downloadedAssets = new(StringComparer.Ordinal);

            foreach (HtmlCrawlPage page in result.Pages) {
                if (!string.IsNullOrEmpty(page.Url)) {
                    visited.Add(page.Url);
                }
                if (!string.IsNullOrWhiteSpace(page.RequestedUrl) && TryResolveAbsoluteUri(startUri, page.RequestedUrl!, out Uri? requestedUri)) {
                    visited.Add(NormalizeUrl(requestedUri!, resolvedOptions));
                }

                if (!string.IsNullOrWhiteSpace(page.ContentFingerprint) && !string.IsNullOrWhiteSpace(page.Url) && !contentFingerprints.ContainsKey(page.ContentFingerprint!)) {
                    contentFingerprints[page.ContentFingerprint!] = page.Url;
                }
            }

            foreach (HtmlCrawlAsset asset in result.Assets) {
                if (!string.IsNullOrWhiteSpace(asset.Url)) {
                    downloadedAssets.Add(asset.Url);
                }
            }

            foreach (HtmlCrawlPage page in result.SkippedPages) {
                if (!string.IsNullOrEmpty(page.Url)) {
                    visited.Add(page.Url);
                }
                if (!string.IsNullOrWhiteSpace(page.RequestedUrl) && TryResolveAbsoluteUri(startUri, page.RequestedUrl!, out Uri? requestedUri)) {
                    visited.Add(NormalizeUrl(requestedUri!, resolvedOptions));
                }
            }

            if (resolvedOptions.MaxConcurrentPageRequests > 1 && result.PendingPages.Any(item => item.Render)) {
                throw new InvalidOperationException(RenderedFollowUpConcurrencyError);
            }
            foreach (HtmlCrawlPendingItem item in result.PendingPages) {
                if (TryResolveAbsoluteUri(startUri, item.Url, out Uri? pendingUri)) {
                    EnqueuePage(pendingUri!, item.ParentUrl, item.Depth, pending, queued, resolvedOptions, item.Data, item.Priority, item.Render, item.WasPrefetched);
                }
            }

            using HttpClient client = CreateClient(resolvedOptions, startUri);
            if (resolvedOptions.MaxConcurrentPageRequests > 1) {
                robotsAccess = new SemaphoreSlim(1, 1);
                prefetchWindow = new CrawlPrefetchWindow(cancellationToken);
                // Page responses are limited per origin only; the prefetch window bounds the crawl as a whole.
                requestGate = new HtmlHostRequestGate(resolvedOptions.MaxConcurrentPageRequestsPerOrigin, int.MaxValue);
                resolvedOptions.PageRequestGate = requestGate;
                resolvedOptions.PageRequestDelay = async (uri, token) => {
                    await robotsAccess.WaitAsync(token).ConfigureAwait(false);
                    try { return await GetEffectiveDelayAsync(uri, client, resolvedOptions, robotsCache, token).ConfigureAwait(false); }
                    finally { robotsAccess.Release(); }
                };
            }
            async Task<RobotsDocument?> ReadRobotsAsync(Uri uri) {
                if (robotsAccess != null) await robotsAccess.WaitAsync(cancellationToken).ConfigureAwait(false);
                try { return await GetRobotsDocumentAsync(uri, client, resolvedOptions, robotsCache, cancellationToken).ConfigureAwait(false); }
                finally { robotsAccess?.Release(); }
            }


            int fetchedCount = result.Pages.Count + result.SkippedPages.Count(page => page.StatusCode.HasValue
                || page.SkipReason == HtmlCrawlSkipReason.DuplicateContent || page.SkipReason == HtmlCrawlSkipReason.UnsupportedContentType);
            if (fetchedCount == 0 && result.PendingPages.Count == 0) {
                EnqueuePage(startUri, null, 0, pending, queued, resolvedOptions);
            }

            await DiscoverSitemapCandidatesAsync(startUri, client, resolvedOptions, robotsCache, result, pending, queued, visited, cancellationToken).ConfigureAwait(false);
            if (pending.Any(request => request.Priority != 0)) OrderByPriority(pending);
            if (persistSnapshots) {
                await checkpointWriter!.SaveAsync(result, pending, cancellationToken).ConfigureAwait(false);
            }

            int previousDelay = 0;
            while (pending.Count > 0 && (fetchedCount < resolvedOptions.MaxPages || prefetchWindow?.Count > 0)) {
                cancellationToken.ThrowIfCancellationRequested();
                if (prefetchWindow != null && prefetchWindow.Count == 0) {
                    int windowSize = Math.Min(resolvedOptions.MaxConcurrentPageRequests, resolvedOptions.MaxPages - fetchedCount);
                    foreach (CrawlRequest candidate in pending.Take(windowSize)) {
                        string key = NormalizeUrl(candidate.Uri, resolvedOptions);
                        if ((visited.Contains(key) && !candidate.WasPrefetched) || candidate.Render) continue;
                        if (resolvedOptions.RespectRobotsTxt) {
                            RobotsDocument? candidateRobots = await ReadRobotsAsync(candidate.Uri).ConfigureAwait(false);
                            if (candidateRobots != null && !IsAllowedByRobots(candidateRobots, candidate.Uri)) continue;
                        }
                        refreshPages.TryGetValue(candidate.Uri.AbsoluteUri, out HtmlCrawlPage? cached);
                        prefetchWindow.Add(key, candidate, client, resolvedOptions, structuredSchema, cached);
                    }
                }
                CrawlRequest next = pending.Dequeue();
                string normalizedUrl = NormalizeUrl(next.Uri, resolvedOptions);
                bool alreadyVisited = !visited.Add(normalizedUrl);
                Task<FetchedPageData>? duplicateDownload = null;
                if (alreadyVisited) {
                    prefetchWindow?.TryTake(normalizedUrl, out duplicateDownload);
                    if (duplicateDownload == null && !next.WasPrefetched) continue;
                }

                if (duplicateDownload == null && resolvedOptions.RespectRobotsTxt) {
                    RobotsDocument? robots = await ReadRobotsAsync(next.Uri).ConfigureAwait(false);
                    if (robots != null && !IsAllowedByRobots(robots, next.Uri)) {
                        result.SkippedPages.Add(CreateSkippedPage(next, HtmlCrawlSkipReason.DisallowedByRobots));
                        if (persistSnapshots) {
                            await checkpointWriter!.SaveAsync(result, pending, cancellationToken).ConfigureAwait(false);
                        }
                        continue;
                    }
                }

                if (prefetchWindow == null) {
                    if (previousDelay > 0) await Task.Delay(previousDelay, cancellationToken).ConfigureAwait(false);
                    previousDelay = await GetEffectiveDelayAsync(next.Uri, client, resolvedOptions, robotsCache, cancellationToken).ConfigureAwait(false);
                }
                fetchedCount++;
                if (alreadyVisited) {
                    if (duplicateDownload == null) {
                        // Resume can consume an interrupted static download without a prefetch window.
                        refreshPages.TryGetValue(next.Uri.AbsoluteUri, out HtmlCrawlPage? cachedPage);
                        duplicateDownload = FetchHttpPageAsync(client, next, resolvedOptions, structuredSchema, cancellationToken, cachedPage, deferExtraction: true);
                    }
                    HtmlCrawlPage duplicate = (await duplicateDownload.ConfigureAwait(false)).Page;
                    cancellationToken.ThrowIfCancellationRequested();
                    resolvedOptions.PageResponseBudget?.ThrowIfExceeded();
                    ApplyRunMetadata(duplicate, result);
                    if (duplicate.Status == HtmlCrawlPageStatus.Failed) {
                        result.Pages.Add(duplicate);
                    } else {
                        duplicate.Status = HtmlCrawlPageStatus.Skipped;
                        duplicate.SkipReason = HtmlCrawlSkipReason.Duplicate;
                        duplicate.Error = "The URL was visited while its download was in progress.";
                        duplicate.HttpCache = null;
                        result.SkippedPages.Add(duplicate);
                    }
                    if (persistSnapshots) await checkpointWriter!.SaveAsync(result, pending, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                HtmlCrawlPage page;
                FetchedPageData fetchedPage;
                if (resolvedOptions.Render || next.Render) {
                    fetchedPage = await FetchRenderedPageAsync(await GetRenderSessionAsync().ConfigureAwait(false), next, resolvedOptions, structuredSchema, cancellationToken).ConfigureAwait(false);
                    page = fetchedPage.Page;
                    page.RenderMode = HtmlCrawlRenderMode.Rendered;
                    page.RenderReasonCode = HtmlCrawlRenderReasonCode.ExplicitRender;
                    page.RenderReason = resolvedOptions.Render
                        ? "Rendered because browser mode was explicitly requested."
                        : "Rendered because the page handler requested browser mode for this URL.";
                } else {
                    refreshPages.TryGetValue(next.Uri.AbsoluteUri, out HtmlCrawlPage? cachedPage);
                    Task<FetchedPageData>? prefetched = null;
                    prefetchWindow?.TryTake(normalizedUrl, out prefetched);
                    fetchedPage = prefetched == null
                        ? await FetchHttpPageAsync(client, next, resolvedOptions, structuredSchema, cancellationToken, cachedPage).ConfigureAwait(false)
                        : await prefetched.ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    resolvedOptions.PageResponseBudget?.ThrowIfExceeded();
                    if (prefetched != null) PopulatePrefetchedPage(fetchedPage, resolvedOptions, structuredSchema);
                    page = fetchedPage.Page;
                    if (appliedProfile == null && string.IsNullOrWhiteSpace(resolvedOptions.ProfileName) && resolvedOptions.AutoProfile) {
                        ProfileSelectionDecision inferredProfileDecision = InferAutoProfile(startUri, fetchedPage.RawHtml, page, customProfiles);
                        if (inferredProfileDecision.Profile != null) {
                            appliedProfile = inferredProfileDecision.Profile;
                            HtmlCrawlProfiles.Apply(resolvedOptions, appliedProfile);
                            result.AppliedProfileName = appliedProfile.Name;
                            result.AppliedProfileReasonCode = inferredProfileDecision.ReasonCode;
                            result.AppliedProfileReason = inferredProfileDecision.Reason;
                            if (!string.IsNullOrWhiteSpace(fetchedPage.RawHtml)) {
                                PopulatePageFromHtml(page, fetchedPage.RawHtml!, new Uri(page.Url), resolvedOptions, structuredSchema);
                            }
                        }
                    }

                    if (resolvedOptions.AutoRender) {
                        AutoRenderDecision decision = EvaluateAutoRender(page, resolvedOptions);
                        page.RenderReasonCode = decision.ReasonCode;
                        page.RenderReason = decision.Reason;
                        if (decision.ShouldRender) {
                            fetchedPage = await FetchRenderedPageAsync(await GetRenderSessionAsync().ConfigureAwait(false), next, resolvedOptions, structuredSchema, cancellationToken).ConfigureAwait(false);
                            page = fetchedPage.Page;
                            page.RenderMode = HtmlCrawlRenderMode.AutoRendered;
                            page.RenderReasonCode = decision.ReasonCode;
                            page.RenderReason = decision.Reason;
                        }
                    } else {
                        page.RenderReasonCode = HtmlCrawlRenderReasonCode.StaticRenderDisabled;
                        page.RenderReason = "Kept static because browser rendering was not enabled.";
                    }
                }

                renderSession?.ThrowIfFaulted();
                visited.Add(page.Url);
                ApplyRunMetadata(page, result);

                if (page.Status == HtmlCrawlPageStatus.Skipped) {
                    result.SkippedPages.Add(page);
                    if (persistSnapshots) {
                        await checkpointWriter!.SaveAsync(result, pending, cancellationToken).ConfigureAwait(false);
                    }
                    continue;
                }

                ApplyCanonicalUrlIfAllowed(page, startUri, resolvedOptions, visited);

                if (TrySkipDuplicateContent(page, resolvedOptions, contentFingerprints, out HtmlCrawlPage? duplicatePage)) {
                    result.SkippedPages.Add(duplicatePage!);
                    if (persistSnapshots) {
                        await checkpointWriter!.SaveAsync(result, pending, cancellationToken).ConfigureAwait(false);
                    }
                    continue;
                }

                if (page.Status == HtmlCrawlPageStatus.Success && page.Rendered && resolvedOptions.RenderedPageObserver != null) {
                    HtmlCrawlRenderedPageContext observerContext = new(renderSession!.Session, page, fetchedPage.RenderedNetworkLog);
                    await resolvedOptions.RenderedPageObserver.ObserveAsync(observerContext, cancellationToken).ConfigureAwait(false);
                }

                result.Pages.Add(page);

                if (resolvedOptions.DownloadAssets && page.AssetUrls.Count > 0) {
                    string? assetsDirectory = persistSnapshots ? ResolveArtifactPaths(persistencePath).AssetsDirectory : null;
                    await DownloadAssetsForPageAsync(client, page, resolvedOptions, result, downloadedAssets, assetsDirectory, cancellationToken).ConfigureAwait(false);
                }

                HtmlCrawlPageContext? handlerContext = null;
                if (page.Status == HtmlCrawlPageStatus.Success && resolvedOptions.PageHandler != null) {
                    handlerContext = new HtmlCrawlPageContext(page, fetchedPage.RawHtml, next.Depth, next.Data);
                    await resolvedOptions.PageHandler(handlerContext, cancellationToken).ConfigureAwait(false);
                }

                if (page.Status == HtmlCrawlPageStatus.Success && next.Depth < resolvedOptions.MaxDepth) {
                    if (handlerContext != null) {
                        QueueFollowRequests(handlerContext, page, next.Depth + 1, startUri, resolvedOptions, pending, queued, visited, result);
                    }
                    if (handlerContext?.FollowLinks != false) {
                        foreach (string link in page.Links) {
                            cancellationToken.ThrowIfCancellationRequested();
                            QueueCandidate(link, page.Url, next.Depth + 1, startUri, resolvedOptions, pending, queued, visited, result);
                        }
                    }
                    if (pending.Any(request => request.Priority != 0)) OrderByPriority(pending);
                }
                if (resolvedOptions.PageObserver != null) {
                    await resolvedOptions.PageObserver.ObserveAsync(page, cancellationToken).ConfigureAwait(false);
                }
                if (resolvedOptions.StreamSink != null) {
                    HtmlCrawlPage streamedPage = resolvedOptions.RetainPageContent ? page : page.CreateSnapshot();
                    await resolvedOptions.StreamSink(HtmlCrawlStreamEntry.ForPage(streamedPage), cancellationToken).ConfigureAwait(false);
                    if (handlerContext != null) {
                        foreach (object item in handlerContext.Items) {
                            await resolvedOptions.StreamSink(HtmlCrawlStreamEntry.ForItem(streamedPage, item), cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
                if (persistSnapshots) {
                    await checkpointWriter!.SaveAsync(result, pending, cancellationToken).ConfigureAwait(false);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            resolvedOptions.PageResponseBudget?.ThrowIfExceeded();
            result.PendingPages = SnapshotPendingPages(pending);
            result.Finished = DateTimeOffset.UtcNow;
            UpdateDerivedResultData(result);
            if (persistSnapshots) {
                await PersistSnapshotAsync(result, persistencePath, pending, cancellationToken, resolvedOptions).ConfigureAwait(false);
                checkpointWriter!.RemoveAfterFinalExport();
            }
            return result;
        } catch (OperationCanceledException error) when (cancellationToken.IsCancellationRequested) {
            throw new OperationCanceledException(error.Message, error, cancellationToken);
        } finally {
            if (prefetchWindow != null) await prefetchWindow.StopAsync().ConfigureAwait(false);
            requestGate?.Dispose();
            robotsAccess?.Dispose();
            checkpointWriter?.RemoveUnpublished();
            try {
                if (renderSession != null) await renderSession.DisposeAsync().ConfigureAwait(false);
            } finally {
                resolvedOptions.ClearSensitiveData();
            }
        }
    }

    private static void ValidateOptions(HtmlCrawlOptions options) {
        if (!options.RetainPageContent && string.IsNullOrWhiteSpace(options.OutputPath) && string.IsNullOrWhiteSpace(options.ResumePath)) {
            throw new ArgumentException("Releasing page content requires OutputPath or ResumePath.", nameof(options.RetainPageContent));
        }
        if (!string.IsNullOrWhiteSpace(options.RefreshPath)) {
            if (!string.IsNullOrWhiteSpace(options.ResumePath)) {
                throw new ArgumentException("RefreshPath and ResumePath select different workflows and cannot be combined.", nameof(options.RefreshPath));
            }
            StringComparison pathComparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!string.IsNullOrWhiteSpace(options.OutputPath)
                && string.Equals(ResolveManifestPath(options.OutputPath!), ResolveManifestPath(options.RefreshPath!), pathComparison)) {
                throw new ArgumentException("A refresh requires a different output manifest so an interrupted run preserves its source.", nameof(options.OutputPath));
            }
        }
        if (options.MaxDepth < 0) {
            throw new ArgumentOutOfRangeException(nameof(options.MaxDepth), "MaxDepth must be zero or greater.");
        }
        if (options.MaxPages <= 0) {
            throw new ArgumentOutOfRangeException(nameof(options.MaxPages), "MaxPages must be greater than zero.");
        }
        if (options.MaxConcurrentPageRequests <= 0) {
            throw new ArgumentOutOfRangeException(nameof(options.MaxConcurrentPageRequests), "MaxConcurrentPageRequests must be greater than zero.");
        }
        if (options.MaxConcurrentPageRequestsPerOrigin <= 0) {
            throw new ArgumentOutOfRangeException(nameof(options.MaxConcurrentPageRequestsPerOrigin), "MaxConcurrentPageRequestsPerOrigin must be greater than zero.");
        }
        if (options.MaxConcurrentPageRequests > 1 && (options.Render || options.AutoRender || options.AutoProfile)) {
            throw new ArgumentException("Concurrent page downloads require static mode without Render, AutoRender or AutoProfile.", nameof(options.MaxConcurrentPageRequests));
        }
        if (options.MaxConcurrentPageRequests > 1 && (options.CacheResponses || !string.IsNullOrWhiteSpace(options.RefreshPath))) {
            throw new ArgumentException("Response caching and refresh require MaxConcurrentPageRequests to be one so cache decisions use ordered cookie state.", nameof(options.MaxConcurrentPageRequests));
        }
        if (options.MaximumPageResponseBytes <= 0) {
            throw new ArgumentOutOfRangeException(nameof(options.MaximumPageResponseBytes), "MaximumPageResponseBytes must be greater than zero.");
        }
        if (options.MaximumAssetResponseBytes <= 0) {
            throw new ArgumentOutOfRangeException(nameof(options.MaximumAssetResponseBytes), "MaximumAssetResponseBytes must be greater than zero.");
        }
        if (options.MaximumTotalPageResponseBytes <= 0) {
            throw new ArgumentOutOfRangeException(nameof(options.MaximumTotalPageResponseBytes), "MaximumTotalPageResponseBytes must be greater than zero when supplied.");
        }
        if (options.MaximumTotalAssetResponseBytes <= 0) {
            throw new ArgumentOutOfRangeException(nameof(options.MaximumTotalAssetResponseBytes), "MaximumTotalAssetResponseBytes must be greater than zero when supplied.");
        }
        if (options.Timeout <= 0) {
            throw new ArgumentOutOfRangeException(nameof(options.Timeout), "Timeout must be greater than zero.");
        }
        if (options.HttpRetryCount < 0 || options.HttpRetryCount > 10) {
            throw new ArgumentOutOfRangeException(nameof(options.HttpRetryCount), "HttpRetryCount must be between zero and ten.");
        }
        if (options.DelayMs < 0) {
            throw new ArgumentOutOfRangeException(nameof(options.DelayMs), "DelayMs must be zero or greater.");
        }
        if (options.WaitAfterLoadMs < 0) {
            throw new ArgumentOutOfRangeException(nameof(options.WaitAfterLoadMs), "WaitAfterLoadMs must be zero or greater.");
        }
        if (options.AutoScrollSteps <= 0) {
            throw new ArgumentOutOfRangeException(nameof(options.AutoScrollSteps), "AutoScrollSteps must be greater than zero.");
        }
        if (options.AutoScrollDelayMs < 0) {
            throw new ArgumentOutOfRangeException(nameof(options.AutoScrollDelayMs), "AutoScrollDelayMs must be zero or greater.");
        }
        if (options.InteractionDelayMs < 0) {
            throw new ArgumentOutOfRangeException(nameof(options.InteractionDelayMs), "InteractionDelayMs must be zero or greater.");
        }
        if (options.InteractionRepeatCount <= 0) {
            throw new ArgumentOutOfRangeException(nameof(options.InteractionRepeatCount), "InteractionRepeatCount must be greater than zero.");
        }
        if (options.AutoRenderTextWordThreshold <= 0) {
            throw new ArgumentOutOfRangeException(nameof(options.AutoRenderTextWordThreshold), "AutoRenderTextWordThreshold must be greater than zero.");
        }
        if (!string.IsNullOrEmpty(options.PathPrefix) && !options.PathPrefix!.StartsWith("/", StringComparison.Ordinal)) {
            throw new ArgumentException("PathPrefix must start with '/'.", nameof(options.PathPrefix));
        }
    }

    private static async Task DiscoverSitemapCandidatesAsync(
        Uri startUri,
        HttpClient client,
        HtmlCrawlOptions options,
        IDictionary<string, RobotsDocument?> robotsCache,
        HtmlCrawlResult result,
        Queue<CrawlRequest> pending,
        HashSet<string> queued,
        HashSet<string> visited,
        CancellationToken cancellationToken) {
        if (!options.UseSitemaps && options.SitemapUrls.Count == 0) {
            return;
        }

        HashSet<string> initialSitemaps = new(StringComparer.Ordinal);
        foreach (string sitemap in options.SitemapUrls) {
            if (TryResolveAbsoluteUri(startUri, sitemap, out Uri? resolved)) {
                initialSitemaps.Add(NormalizeUrl(resolved!, options));
            }
        }

        if (options.UseSitemaps) {
            RobotsDocument? robots = await GetRobotsDocumentAsync(startUri, client, options, robotsCache, cancellationToken).ConfigureAwait(false);
            if (robots != null) {
                foreach (string sitemap in robots.SitemapUrls) {
                    if (TryResolveAbsoluteUri(startUri, sitemap, out Uri? resolved)) {
                        initialSitemaps.Add(NormalizeUrl(resolved!, options));
                    }
                }
            }

            if (initialSitemaps.Count == 0) {
                initialSitemaps.Add(NormalizeUrl(new Uri(startUri, "/sitemap.xml"), options));
            }
        }

        Queue<Uri> sitemapQueue = new();
        HashSet<string> processedSitemaps = new(StringComparer.Ordinal);
        foreach (string sitemap in initialSitemaps) {
            if (Uri.TryCreate(sitemap, UriKind.Absolute, out Uri? sitemapUri) && processedSitemaps.Add(sitemap)) {
                sitemapQueue.Enqueue(sitemapUri);
            }
        }

        HtmlHttpFetchOptions sitemapFetchOptions = new() {
            MaximumResponseBytes = options.MaximumPageResponseBytes,
            ResponseBudget = options.PageResponseBudget
        };

        while (sitemapQueue.Count > 0) {
            cancellationToken.ThrowIfCancellationRequested();
            Uri sitemapUri = sitemapQueue.Dequeue();
            if (!IsCrawlHostAllowed(sitemapUri, startUri, options)) continue;
            result.SitemapUrls.Add(sitemapUri.AbsoluteUri);

            string xml;
            try {
                HtmlHttpTextResult sitemapResponse = await HtmlUtilities.GetTextWithProperEncodingAsync(client, sitemapUri.AbsoluteUri, sitemapFetchOptions, cancellationToken).ConfigureAwait(false);
                xml = sitemapResponse.Content;
                sitemapUri = sitemapResponse.FinalUri ?? sitemapUri;
            } catch (HtmlCrawlBudgetExceededException) {
                throw;
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
                throw;
            } catch {
                options.PageResponseBudget?.ThrowIfExceeded();
                continue;
            }

            XDocument document;
            try {
                // Sitemaps never need a DTD; one is refused like any other unreadable sitemap and the sitemap is skipped.
                document = HtmlXmlLoader.Load(xml, System.Xml.DtdProcessing.Prohibit);
            } catch {
                continue;
            }

            XElement? root = document.Root;
            if (root == null) {
                continue;
            }

            if (root.Name.LocalName.Equals("sitemapindex", StringComparison.OrdinalIgnoreCase)) {
                foreach (string nested in document.Descendants().Where(x => x.Name.LocalName == "loc").Select(x => x.Value.Trim())) {
                    if (!TryResolveAbsoluteUri(sitemapUri, nested, out Uri? nestedUri)) {
                        continue;
                    }

                    string normalizedNested = NormalizeUrl(nestedUri!, options);
                    if (processedSitemaps.Add(normalizedNested)) {
                        sitemapQueue.Enqueue(nestedUri!);
                    }
                }
                continue;
            }

            if (!root.Name.LocalName.Equals("urlset", StringComparison.OrdinalIgnoreCase)) {
                continue;
            }

            foreach (string location in document.Descendants().Where(x => x.Name.LocalName == "loc").Select(x => x.Value.Trim())) {
                string candidate = Uri.TryCreate(sitemapUri, location, out Uri? resolvedLocation) ? resolvedLocation.AbsoluteUri : location;
                QueueCandidate(candidate, sitemapUri.AbsoluteUri, 0, startUri, options, pending, queued, visited, result);
            }
        }
    }

    private static void QueueCandidate(
        string candidateUrl,
        string? parentUrl,
        int depth,
        Uri startUri,
        HtmlCrawlOptions options,
        Queue<CrawlRequest> pending,
        HashSet<string> queued,
        HashSet<string> visited,
        HtmlCrawlResult result,
        Dictionary<string, string>? data = null,
        int priority = 0,
        bool render = false) {
        if (!TryResolveAbsoluteUri(startUri, candidateUrl, out Uri? candidateUri)) {
            result.SkippedPages.Add(CreateSkippedPage(candidateUrl, parentUrl, depth, HtmlCrawlSkipReason.InvalidUrl));
            return;
        }

        HtmlCrawlSkipReason skipReason = GetSkipReasonForCandidate(candidateUri!, startUri, options);
        if (skipReason != HtmlCrawlSkipReason.None) {
            result.SkippedPages.Add(CreateSkippedPage(candidateUri!.AbsoluteUri, parentUrl, depth, skipReason));
            return;
        }

        string normalized = NormalizeUrl(candidateUri!, options);
        if (queued.Contains(normalized) || visited.Contains(normalized)) {
            return;
        }

        EnqueuePage(candidateUri!, parentUrl, depth, pending, queued, options, data, priority, render);
    }

    private static void EnqueuePage(
        Uri uri,
        string? parentUrl,
        int depth,
        Queue<CrawlRequest> pending,
        HashSet<string> queued,
        HtmlCrawlOptions options,
        Dictionary<string, string>? data = null,
        int priority = 0,
        bool render = false,
        bool wasPrefetched = false) {
        string normalized = NormalizeUrl(uri, options);
        pending.Enqueue(new CrawlRequest {
            Uri = uri,
            ParentUrl = parentUrl,
            Depth = depth,
            Data = data,
            Priority = priority,
            Render = render,
            WasPrefetched = wasPrefetched
        });
        queued.Add(normalized);
    }

    private static void QueueFollowRequests(
        HtmlCrawlPageContext context,
        HtmlCrawlPage page,
        int depth,
        Uri startUri,
        HtmlCrawlOptions options,
        Queue<CrawlRequest> pending,
        HashSet<string> queued,
        HashSet<string> visited,
        HtmlCrawlResult result) {
        Uri baseUri = new(page.ResolutionBaseUrl ?? page.Url);
        foreach (HtmlCrawlPageContext.FollowRequest request in context.Requests) {
            if (request.Render && options.MaxConcurrentPageRequests > 1) {
                throw new InvalidOperationException(RenderedFollowUpConcurrencyError);
            }
            string candidate = Uri.TryCreate(baseUri, request.Url, out Uri? resolved) ? resolved.AbsoluteUri : request.Url;
            QueueCandidate(candidate, page.Url, depth, startUri, options, pending, queued, visited, result, request.Data, request.Priority, request.Render);
        }
    }

    private const string RenderedFollowUpConcurrencyError = "Rendered follow-up requests require MaxConcurrentPageRequests to be one.";

    private static void OrderByPriority(Queue<CrawlRequest> pending) {
        // Prefetched downloads keep their page-budget slots ahead of new follow-ups, including after resume.
        // OrderByDescending is stable, so equal priorities keep their queue order.
        CrawlRequest[] ordered = pending
            .OrderByDescending(request => request.WasPrefetched)
            .ThenByDescending(request => request.Priority)
            .ToArray();
        pending.Clear();
        foreach (CrawlRequest request in ordered) pending.Enqueue(request);
    }

    private static HtmlCrawlSkipReason GetSkipReasonForCandidate(Uri candidate, Uri startUri, HtmlCrawlOptions options) {
        if ((candidate.Scheme != Uri.UriSchemeHttp && candidate.Scheme != Uri.UriSchemeHttps) ||
            !Uri.IsWellFormedUriString(candidate.AbsoluteUri, UriKind.Absolute)) {
            return HtmlCrawlSkipReason.InvalidUrl;
        }

        if (options.RestrictToHost && !IsHostInScope(candidate.Host, startUri.Host, options.IncludeSubdomains)) {
            return HtmlCrawlSkipReason.OutsideHost;
        }

        string pathPrefix = NormalizePathPrefix(options.PathPrefix);
        if (!string.IsNullOrEmpty(pathPrefix) &&
            !candidate.AbsolutePath.StartsWith(pathPrefix, StringComparison.Ordinal)) {
            return HtmlCrawlSkipReason.OutsidePathScope;
        }

        if (options.SkipKnownAssetUrls && MatchesAny(candidate.AbsolutePath, options.IgnoredAssetPathPatterns)) {
            return HtmlCrawlSkipReason.AssetPath;
        }

        string url = NormalizeUrl(candidate, options);
        if (options.IncludePatterns.Count > 0 && !MatchesAny(url, options.IncludePatterns)) {
            return HtmlCrawlSkipReason.NotIncludedByPattern;
        }

        if (options.ExcludePatterns.Count > 0 && MatchesAny(url, options.ExcludePatterns)) {
            return HtmlCrawlSkipReason.ExcludedByPattern;
        }

        return HtmlCrawlSkipReason.None;
    }

}
