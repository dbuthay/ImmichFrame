<script lang="ts">
	import * as api from '$lib/index';
	import ProgressBar from '$lib/components/elements/progress-bar.svelte';
	import { slideshowStore } from '$lib/stores/slideshow.store';
	import { clientIdentifierStore, authSecretStore } from '$lib/stores/persist.store';
	import { onDestroy, onMount, setContext, tick } from 'svelte';
	import { SvelteSet } from 'svelte/reactivity';
	import OverlayControls from '../elements/overlay-controls.svelte';
	import LikeHeart from '../elements/like-heart.svelte';
	import ActionToast from '../elements/action-toast.svelte';
	import AssetComponent from '../elements/asset-component.svelte';
	import type AssetComponentInstance from '../elements/asset-component.svelte';
	import { configStore } from '$lib/stores/config.store';
	import { applyBaseFontSize, applyFrameColors } from '$lib/hooks/useTheme';
	import ErrorElement from '../elements/error-element.svelte';
	import Clock from '../elements/clock.svelte';
	import Appointments from '../elements/appointments.svelte';
	import LoadingElement from '../elements/LoadingElement.svelte';
	import { page } from '$app/state';
	import { ProgressBarLocation, ProgressBarStatus } from '../elements/progress-bar.types';
	import { isImageAsset, isVideoAsset } from '$lib/constants/asset-type';

	interface AssetsState {
		assets: [string, api.AssetResponseDto, api.AssetFaceResponseDto[], api.AlbumResponseDto[]][];
		error: boolean;
		loaded: boolean;
		split: boolean;
		hasBday: boolean;
	}

	api.init();

	const PRELOAD_ASSETS = 5;
	const TRANSITION_WATCHDOG_MS = 10000;
	const VIDEO_STALL_MS = 15000;
	const CURSOR_HIDE_MS = 2000;
	const RELOAD_ON_ERROR_MS = 30000;
	const TOAST_MS = 5000;
	const ERROR_TOAST_MS = 8000;

	let assetHistory: api.AssetResponseDto[] = $state([]);
	let assetBacklog: api.AssetResponseDto[] = $state([]);

	let displayingAssets: api.AssetResponseDto[] = $state([]);

	const { restartProgress, stopProgress, instantTransition } = slideshowStore;

	let progressBarStatus: ProgressBarStatus = $state(ProgressBarStatus.Playing);
	let progressBar: ProgressBar = $state() as ProgressBar;
	let assetComponent: AssetComponentInstance = $state() as AssetComponentInstance;
	let currentDuration: number = $state($configStore.interval ?? 20);

	let consecutiveErrorSkips = 0;
	let errorSkipScheduled = false;
	let watchdogTimer: number | undefined;
	let videoStallTimeout: number | undefined;
	let timeoutId: number | undefined;

	let userPaused: boolean = $state(false);

	let error: boolean = $state(false);
	let infoVisible: boolean = $state(false);
	let authError: boolean = $state(false);
	let errorMessage: string = $state('');
	let assetsState: AssetsState = $state({
		assets: [],
		error: false,
		loaded: false,
		split: false,
		hasBday: false
	});
	let assetPromisesDict: Record<
		string,
		Promise<[string, api.AssetResponseDto, api.AssetFaceResponseDto[], api.AlbumResponseDto[]]>
	> = {};

	let unsubscribeRestart: () => void;
	let unsubscribeStop: () => void;
	let refreshInterval: number;

	let cursorVisible = $state(true);

	// Like / unlike / dislike from the frame. The server only allows them when AllowFrameActions is on.
	const actionsEnabled = $derived($configStore.allowFrameActions === true);
	// Disliked here: kept out of the queue even if a batch fetched before the dislike still has them.
	const dislikedIds = new SvelteSet<string>();
	let heart: { id: number; liked: boolean; left: number } | null = $state(null);
	let toast: { id: number; message: string; error: boolean; undo?: () => void } | null =
		$state(null);
	let toastTimer: number | undefined;
	let heartTimer: number | undefined;
	let feedbackId = 0;

	const authsecret = page.url.searchParams.get('authsecret');

	if (authsecret && authsecret != $authSecretStore) {
		authSecretStore.set(authsecret);
		api.init();
	}

	const hideCursor = () => {
		cursorVisible = false;
	};

	setContext('close', provideClose);

	async function provideClose() {
		infoVisible = false;
		userPaused = false;
		await assetComponent?.play?.();
		await progressBar.play();
	}

	const showCursor = () => {
		cursorVisible = true;
		clearTimeout(timeoutId);
		timeoutId = window.setTimeout(hideCursor, CURSOR_HIDE_MS);
	};

	async function updateAssetPromises() {
		for (let asset of displayingAssets) {
			if (!(asset.id in assetPromisesDict)) {
				assetPromisesDict[asset.id] = loadAsset(asset);
			}
		}
		for (let i = 0; i < PRELOAD_ASSETS; i++) {
			if (i >= assetBacklog.length) {
				break;
			}
			if (!(assetBacklog[i].id in assetPromisesDict)) {
				assetPromisesDict[assetBacklog[i].id] = loadAsset(assetBacklog[i]);
			}
		}
		// Collect keys to remove first to avoid modifying dict during async iteration
		const keysToRemove = Object.keys(assetPromisesDict).filter(
			(key) =>
				!displayingAssets.find((item) => item.id === key) &&
				!assetBacklog.find((item) => item.id === key)
		);

		keysToRemove.forEach((key) => {
			const promise = assetPromisesDict[key];
			delete assetPromisesDict[key];
			promise
				.then(([url]) => revokeObjectUrl(url))
				.catch((err) => console.warn('Failed to resolve asset during cleanup:', err));
		});
	}

	async function loadAssets() {
		try {
			let assetRequest = await api.getAssets({ clientIdentifier: $clientIdentifierStore });

			if (assetRequest.status != 200) {
				if (assetRequest.status == 401) {
					authError = true;
				}
				error = true;
				return;
			}

			error = false;
			assetBacklog = assetRequest.data.filter(
				(asset) => (isImageAsset(asset) || isVideoAsset(asset)) && !dislikedIds.has(asset.id)
			);
		} catch {
			error = true;
		}
	}

	let isHandlingAssetTransition = $state(false);
	let transitionEpoch = 0;
	let pendingTransition: { previous: boolean; instant: boolean } | null = $state(null);

	const handleDone = async (previous: boolean = false, instant: boolean = false) => {
		if (isHandlingAssetTransition) {
			pendingTransition = { previous, instant };
			return;
		}

		const currentEpoch = ++transitionEpoch;
		isHandlingAssetTransition = true;

		clearTimeout(watchdogTimer);
		clearTimeout(videoStallTimeout);
		// Watchdog: If the transition (fetching/loading assets) hangs, force-release the lock.
		watchdogTimer = window.setTimeout(() => {
			if (currentEpoch === transitionEpoch && isHandlingAssetTransition) {
				console.error('Transition watchdog triggered: Force-resetting lock due to hang');
				isHandlingAssetTransition = false;

				// Bump the epoch so the original (still-awaiting) transition becomes a no-op
				// when/if it eventually resolves, and force a fresh advance.
				transitionEpoch++;
				const next = pendingTransition ?? { previous: false, instant: true };
				pendingTransition = null;
				handleDone(next.previous, next.instant).catch((err) => {
					console.error('handleDone failed:', err);
					isHandlingAssetTransition = false;
				});
			}
		}, TRANSITION_WATCHDOG_MS);

		try {
			userPaused = false;
			progressBar.restart(false);
			$instantTransition = instant;
			if (previous) await getPreviousAssets();
			else await getNextAssets();
			await tick();

			if (currentEpoch !== transitionEpoch) return;

			await assetComponent?.play?.();
			progressBar.play();
			consecutiveErrorSkips = 0;
		} finally {
			if (currentEpoch === transitionEpoch) {
				isHandlingAssetTransition = false;
				clearTimeout(watchdogTimer);

				if (pendingTransition) {
					const next = pendingTransition;
					pendingTransition = null;
					handleDone(next.previous, next.instant).catch((err) => {
						console.error('handleDone failed:', err);
						isHandlingAssetTransition = false;
					});
				}
			}
		}
	};

	async function getNextAssets() {
		if (!assetBacklog.length) {
			await loadAssets();
		}

		if (!error && !assetBacklog.length) {
			error = true;
			errorMessage = 'No assets were found! Check your configuration.';
			return;
		}

		const useSplit = shouldUseSplitView(assetBacklog);
		const next = assetBacklog.splice(0, useSplit ? 2 : 1);

		if (displayingAssets.length) {
			assetHistory.push(...displayingAssets.filter((asset) => !dislikedIds.has(asset.id)));
		}

		if (assetHistory.length > 250) {
			assetHistory = assetHistory.slice(-250);
		}

		displayingAssets = next;
		await updateAssetPromises();
		assetsState = await pickAssets(next);
	}

	async function getPreviousAssets() {
		if (!assetHistory.length) {
			return;
		}

		const useSplit = shouldUseSplitView(assetHistory.slice(-2));
		const next = assetHistory.splice(useSplit ? -2 : -1);

		if (displayingAssets.length) {
			assetBacklog.unshift(...displayingAssets);
		}

		displayingAssets = next;
		await updateAssetPromises();
		assetsState = await pickAssets(next);
	}

	function isPortrait(asset: api.AssetResponseDto) {
		if (isVideoAsset(asset)) {
			return false;
		}

		const isFlipped = (orientation: number) => [5, 6, 7, 8].includes(orientation);
		let assetHeight = asset.exifInfo?.exifImageHeight ?? 0;
		let assetWidth = asset.exifInfo?.exifImageWidth ?? 0;
		if (isFlipped(Number(asset.exifInfo?.orientation ?? 0))) {
			[assetHeight, assetWidth] = [assetWidth, assetHeight];
		}
		return assetHeight > assetWidth;
	}

	function shouldUseSplitView(assets: api.AssetResponseDto[]): boolean {
		return (
			$configStore.layout?.trim().toLowerCase() === 'splitview' &&
			assets.length > 1 &&
			isImageAsset(assets[0]) &&
			isImageAsset(assets[1]) &&
			isPortrait(assets[0]) &&
			isPortrait(assets[1])
		);
	}

	function hasBirthday(assets: api.AssetResponseDto[]) {
		let today = new Date();
		let hasBday: boolean = false;

		for (let asset of assets) {
			for (let person of asset.people ?? []) {
				let birthdate = new Date(person.birthDate ?? '');
				if (birthdate.getDate() === today.getDate() && birthdate.getMonth() === today.getMonth()) {
					hasBday = true;
					break;
				}
			}
			if (hasBday) break;
		}

		return hasBday;
	}

	function updateCurrentDuration(assets: api.AssetResponseDto[]) {
		const durations = assets
			.map((asset) => getAssetDurationSeconds(asset))
			.filter((value) => value > 0);
		const fallback = $configStore.interval ?? 20;
		currentDuration = durations.length ? Math.max(...durations) : fallback;
	}

	function getAssetDurationSeconds(asset: api.AssetResponseDto) {
		if (isVideoAsset(asset)) {
			const parsed = parseAssetDuration(asset.duration);
			const fallback = $configStore.interval ?? 20;
			return parsed > 0 ? parsed : fallback;
		}
		return $configStore.interval ?? 20;
	}

	function parseAssetDuration(duration?: number | null) {
		if (!duration || duration <= 0) {
			return 0;
		}
		return duration / 1000; // milliseconds → seconds
	}

	async function pickAssets(assets: api.AssetResponseDto[]) {
		let newAssets = [];
		try {
			updateCurrentDuration(assets);
			for (let asset of assets) {
				let img = await assetPromisesDict[asset.id];
				newAssets.push(img);
			}
			return {
				assets: newAssets,
				error: false,
				loaded: true,
				split: assets.length == 2 && assets.every(isImageAsset),
				hasBday: hasBirthday(assets)
			};
		} catch {
			updateCurrentDuration([]);
			return {
				assets: [],
				error: true,
				loaded: false,
				split: false,
				hasBday: false
			};
		}
	}

	async function loadAsset(assetResponse: api.AssetResponseDto) {
		let assetUrl: string;

		if (isVideoAsset(assetResponse)) {
			// Stream videos directly instead of preloading
			assetUrl = api.getAssetStreamUrl(
				assetResponse.id,
				$clientIdentifierStore,
				assetResponse.type
			);
		} else {
			// Preload images as blobs
			const req = await api.getAsset(assetResponse.id, {
				clientIdentifier: $clientIdentifierStore,
				assetType: assetResponse.type
			});
			if (req.status != 200) {
				throw new Error(`Failed to load asset ${assetResponse.id}: status ${req.status}`);
			}
			assetUrl = getObjectUrl(req.data);
		}

		let album: api.AlbumResponseDto[] | null = null;
		if ($configStore.showAlbumName) {
			const albumReq = await api.getAlbumInfo(assetResponse.id, {
				clientIdentifier: $clientIdentifierStore
			});
			album = albumReq.data ?? [];
		}

		// if the people array is already populated, there is no need to call the API again
		if ($configStore.showPeopleDesc && (assetResponse.people ?? []).length == 0) {
			const assetInfoRequest = await api.getAssetInfo(assetResponse.id, {
				clientIdentifier: $clientIdentifierStore
			});
			assetResponse.people = assetInfoRequest.data.people;
		}

		let faces: api.AssetFaceResponseDto[] = [];
		if (!isVideoAsset(assetResponse) && ($configStore.imageZoom || $configStore.imagePan)) {
			const facesRequest = await api.getAssetFaces(assetResponse.id, {
				clientIdentifier: $clientIdentifierStore
			});
			faces = facesRequest.data;
		}

		return [assetUrl, assetResponse, faces, album] as [
			string,
			api.AssetResponseDto,
			api.AssetFaceResponseDto[],
			api.AlbumResponseDto[]
		];
	}

	// The asset under the pointer: in split view the left or right one. The keyboard acts on the first.
	function targetAsset(x?: number): { asset: api.AssetResponseDto; left: number } | null {
		if (!displayingAssets.length) return null;
		if (displayingAssets.length > 1) {
			return x !== undefined && x >= 0.5
				? { asset: displayingAssets[1], left: 75 }
				: { asset: displayingAssets[0], left: 25 };
		}
		return { asset: displayingAssets[0], left: 50 };
	}

	function showToast(message: string, options: { error?: boolean; undo?: () => void } = {}) {
		clearTimeout(toastTimer);
		const id = ++feedbackId;
		toast = { id, message, error: options.error ?? false, undo: options.undo };
		toastTimer = window.setTimeout(
			() => {
				if (toast?.id === id) toast = null;
			},
			options.error ? ERROR_TOAST_MS : TOAST_MS
		);
	}

	function showHeart(liked: boolean, left: number) {
		clearTimeout(heartTimer);
		const id = ++feedbackId;
		heart = { id, liked, left };
		heartTimer = window.setTimeout(() => {
			if (heart?.id === id) heart = null;
		}, 1000);
	}

	// The server's ProblemDetails explain what Immich refused and why.
	function problemMessage(response: { status: number; data?: unknown }, fallback: string) {
		const detail = (response.data as api.ProblemDetails | undefined)?.detail;
		return detail || `${fallback} (HTTP ${response.status})`;
	}

	async function setFavorite(asset: api.AssetResponseDto, isFavorite: boolean) {
		const options = { clientIdentifier: $clientIdentifierStore };
		const response = isFavorite
			? await api.favoriteAsset(asset.id, options)
			: await api.unfavoriteAsset(asset.id, options);
		if (response.status !== 204) {
			throw new Error(
				problemMessage(
					response,
					isFavorite ? 'Could not like this photo' : 'Could not unlike this photo'
				)
			);
		}
		asset.isFavorite = isFavorite;
	}

	async function toggleLike(x?: number) {
		const target = targetAsset(x);
		if (!actionsEnabled || !target) return;
		const { asset, left } = target;
		const liked = !asset.isFavorite;
		showHeart(liked, left);
		try {
			await setFavorite(asset, liked);
			showToast(liked ? 'Liked' : 'Unliked', {
				undo: async () => {
					try {
						await setFavorite(asset, !liked);
						showToast(liked ? 'Like undone' : 'Unlike undone');
					} catch (err) {
						showToast(errorText(err), { error: true });
					}
				}
			});
		} catch (err) {
			heart = null;
			showToast(errorText(err), { error: true });
		}
	}

	async function dislike(x?: number) {
		const target = targetAsset(x);
		if (!actionsEnabled || !target) return;
		const { asset } = target;
		try {
			const response = await api.addAssetToReview(asset.id, {
				clientIdentifier: $clientIdentifierStore
			});
			if (response.status !== 204) {
				throw new Error(problemMessage(response, 'Could not move this photo to review'));
			}
		} catch (err) {
			showToast(errorText(err), { error: true });
			return;
		}

		dislikedIds.add(asset.id);
		assetBacklog = assetBacklog.filter((item) => item.id !== asset.id);
		assetHistory = assetHistory.filter((item) => item.id !== asset.id);
		showToast('Moved to review', {
			undo: async () => {
				try {
					const response = await api.removeAssetFromReview(asset.id, {
						clientIdentifier: $clientIdentifierStore
					});
					if (response.status !== 204) {
						throw new Error(problemMessage(response, 'Could not undo the dislike'));
					}
					dislikedIds.delete(asset.id);
					showToast('Back in the slideshow');
				} catch (err) {
					showToast(errorText(err), { error: true });
				}
			}
		});

		// Only move on if the disliked photo is still on screen.
		if (displayingAssets.some((item) => item.id === asset.id)) {
			infoVisible = false;
			await handleDone(false, true);
		}
	}

	function errorText(err: unknown) {
		return err instanceof Error && err.message
			? err.message
			: 'Could not reach the ImmichFrame server';
	}

	function getObjectUrl(image: Blob) {
		return URL.createObjectURL(image);
	}

	function revokeObjectUrl(url: string) {
		// Only revoke blob URLs, not streaming URLs
		if (!url.startsWith('blob:')) return;
		try {
			URL.revokeObjectURL(url);
		} catch {
			console.warn('Failed to revoke object URL:', url);
		}
	}

	// The configured theme applies to the slideshow only — the admin UI keeps
	// the @immich/ui defaults.
	$effect(() => applyFrameColors($configStore));
	$effect(() => applyBaseFontSize($configStore.baseFontSize));

	onMount(() => {
		window.addEventListener('mousemove', showCursor);
		window.addEventListener('click', showCursor);

		// 30 second reload on error
		refreshInterval = window.setInterval(() => {
			if (error) window.location.reload();
		}, RELOAD_ON_ERROR_MS);

		unsubscribeRestart = restartProgress.subscribe((value) => {
			if (value) {
				progressBar.restart(value);
				assetComponent?.play?.();
			}
		});

		unsubscribeStop = stopProgress.subscribe((value) => {
			if (value) {
				progressBar.restart(false);
				assetComponent?.pause?.();
			}
		});

		getNextAssets();

		return () => {
			window.removeEventListener('mousemove', showCursor);
			window.removeEventListener('click', showCursor);
			window.clearInterval(refreshInterval);
			window.clearTimeout(timeoutId);
			window.clearTimeout(videoStallTimeout);
			window.clearTimeout(watchdogTimer);
			window.clearTimeout(toastTimer);
			window.clearTimeout(heartTimer);
		};
	});

	onDestroy(async () => {
		if (unsubscribeRestart) {
			unsubscribeRestart();
		}

		if (unsubscribeStop) {
			unsubscribeStop();
		}

		const revokes = Object.values(assetPromisesDict).map(async (p) => {
			try {
				const [url] = await p;
				revokeObjectUrl(url);
			} catch (err) {
				console.warn('Failed to resolve asset during destroy cleanup:', err);
			}
		});
		await Promise.allSettled(revokes);
		assetPromisesDict = {};
	});
</script>

<section class="fixed grid h-dvh-safe w-screen bg-black" class:cursor-none={!cursorVisible}>
	{#if error}
		<ErrorElement {authError} message={errorMessage} />
	{:else if displayingAssets}
		<div class="absolute h-screen w-screen">
			<AssetComponent
				showLocation={$configStore.showImageLocation}
				interval={currentDuration}
				showPhotoDate={$configStore.showPhotoDate}
				showImageDesc={$configStore.showImageDesc}
				showPeopleDesc={$configStore.showPeopleDesc}
				showTagsDesc={$configStore.showTagsDesc}
				showAlbumName={$configStore.showAlbumName}
				{...assetsState}
				imageFill={$configStore.imageFill}
				imageZoom={$configStore.imageZoom}
				imagePan={$configStore.imagePan}
				bind:this={assetComponent}
				bind:showInfo={infoVisible}
				playAudio={$configStore.playAudio}
				onVideoWaiting={async () => {
					await progressBar.pause();
					clearTimeout(videoStallTimeout);
					if (userPaused) return;

					videoStallTimeout = window.setTimeout(
						() => {
							if (!userPaused) {
								console.warn('Video stalled, skipping...');
								handleDone(false, true);
							}
						},
						Math.max(5000, Math.min(VIDEO_STALL_MS, currentDuration * 1000))
					);
				}}
				onVideoPlaying={async () => {
					consecutiveErrorSkips = 0;
					clearTimeout(videoStallTimeout);
					if (!userPaused) {
						await progressBar.play();
					}
				}}
				onAssetError={async () => {
					if (errorSkipScheduled) return;
					errorSkipScheduled = true;

					consecutiveErrorSkips++;
					if (consecutiveErrorSkips > 10) {
						error = true;
						errorMessage =
							'Too many consecutive asset load failures. Please check your network or server connection.';
						errorSkipScheduled = false;
						return;
					}

					await handleDone(false, true);
					errorSkipScheduled = false;
				}}
			/>
		</div>

		{#if $configStore.showClock}
			<Clock />
		{/if}

		<Appointments />

		<OverlayControls
			next={async () => {
				await handleDone(false, true);
				infoVisible = false;
			}}
			back={async () => {
				await handleDone(true, true);
				infoVisible = false;
			}}
			pause={async () => {
				infoVisible = false;
				if (progressBarStatus == ProgressBarStatus.Paused) {
					userPaused = false;
					await assetComponent?.play?.();
					await progressBar.play();
				} else {
					userPaused = true;
					await assetComponent?.pause?.();
					await progressBar.pause();
				}
			}}
			showInfo={async () => {
				if (infoVisible) {
					infoVisible = false;
					userPaused = false;
					await assetComponent?.play?.();
					await progressBar.play();
				} else {
					infoVisible = true;
					userPaused = true;
					await assetComponent?.pause?.();
					await progressBar.pause();
				}
			}}
			bind:status={progressBarStatus}
			bind:infoVisible
			overlayVisible={cursorVisible}
			{actionsEnabled}
			like={toggleLike}
			{dislike}
		/>

		{#if heart}
			{#key heart.id}
				<LikeHeart liked={heart.liked} left={heart.left} />
			{/key}
		{/if}

		{#if toast}
			{#key toast.id}
				<ActionToast message={toast.message} error={toast.error} undo={toast.undo} />
			{/key}
		{/if}

		<ProgressBar
			autoplay
			duration={currentDuration}
			hidden={!$configStore.showProgressBar}
			location={ProgressBarLocation.Bottom}
			bind:this={progressBar}
			bind:status={progressBarStatus}
			onDone={handleDone}
		/>
	{:else}
		<LoadingElement />
	{/if}
</section>
