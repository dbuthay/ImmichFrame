<script lang="ts">
	import {
		mdiChevronRight,
		mdiPlay,
		mdiPause,
		mdiChevronLeft,
		mdiInformationOutline
	} from '@mdi/js';
	import Icon from './icon.svelte';
	import { ProgressBarStatus } from './progress-bar.types';

	interface Props {
		status: ProgressBarStatus;
		overlayVisible: boolean;
		infoVisible: boolean;
		next: () => void;
		back: () => void;
		pause: () => void;
		showInfo: () => void;
		// Like/dislike gestures. x: where on the screen (0 left … 1 right), undefined for the keyboard.
		actionsEnabled?: boolean;
		like?: (x?: number) => void;
		dislike?: (x?: number) => void;
	}

	let {
		status = $bindable(),
		overlayVisible,
		infoVisible = $bindable(),
		next,
		back,
		pause,
		showInfo,
		actionsEnabled = false,
		like,
		dislike
	}: Props = $props();

	const TAP_DELAY_MS = 250; // a single tap waits this long for a second one
	const DOUBLE_TAP_MS = 300;
	const DOUBLE_TAP_DISTANCE_PX = 40;
	const LONG_PRESS_MS = 600;
	const LONG_PRESS_MOVE_PX = 12;
	const SUPPRESS_CLICK_MS = 400;

	let pendingTap: number | undefined;
	let pressTimer: number | undefined;
	let pressStart: { x: number; y: number } | null = null;
	let longPressActive = false;
	let lastTapUp = { time: 0, x: 0, y: 0 };
	// The click that ends a double tap or a long press must not also navigate.
	let suppressClicksUntil = 0;

	const fraction = (clientX: number) => clientX / Math.max(window.innerWidth, 1);

	function tap(action: () => void) {
		if (!actionsEnabled) {
			action();
			return;
		}
		if (performance.now() < suppressClicksUntil || longPressActive) return;
		clearTimeout(pendingTap);
		pendingTap = window.setTimeout(() => {
			pendingTap = undefined;
			action();
		}, TAP_DELAY_MS);
	}

	function cancelPendingTap() {
		clearTimeout(pendingTap);
		pendingTap = undefined;
	}

	function cancelLongPress() {
		clearTimeout(pressTimer);
		pressTimer = undefined;
		pressStart = null;
	}

	function onPointerDown(event: PointerEvent) {
		if (!actionsEnabled || !event.isPrimary || event.button !== 0) return;
		cancelLongPress();
		pressStart = { x: event.clientX, y: event.clientY };
		const x = fraction(event.clientX);
		pressTimer = window.setTimeout(() => {
			pressTimer = undefined;
			pressStart = null;
			longPressActive = true;
			lastTapUp.time = 0;
			cancelPendingTap();
			dislike?.(x);
		}, LONG_PRESS_MS);
	}

	function onPointerMove(event: PointerEvent) {
		if (!pressStart || !event.isPrimary) return;
		const moved = Math.hypot(event.clientX - pressStart.x, event.clientY - pressStart.y);
		if (moved > LONG_PRESS_MOVE_PX) cancelLongPress();
	}

	function onPointerUp(event: PointerEvent) {
		if (!actionsEnabled || !event.isPrimary) return;
		const now = performance.now();
		if (longPressActive) {
			longPressActive = false;
			suppressClicksUntil = now + SUPPRESS_CLICK_MS;
			return;
		}
		cancelLongPress();

		const isDoubleTap =
			now - lastTapUp.time < DOUBLE_TAP_MS &&
			Math.hypot(event.clientX - lastTapUp.x, event.clientY - lastTapUp.y) < DOUBLE_TAP_DISTANCE_PX;
		if (isDoubleTap) {
			lastTapUp.time = 0;
			cancelPendingTap();
			suppressClicksUntil = now + SUPPRESS_CLICK_MS;
			like?.(fraction(event.clientX));
		} else {
			lastTapUp = { time: now, x: event.clientX, y: event.clientY };
		}
	}

	function onPointerCancel() {
		cancelLongPress();
		if (longPressActive) {
			longPressActive = false;
			suppressClicksUntil = performance.now() + SUPPRESS_CLICK_MS;
		}
	}

	$effect(() => () => {
		cancelPendingTap();
		cancelLongPress();
	});

	function shortcuts(_node: Window, shortcutList: { key: string; action: () => void }[]) {
		function handleKeyDown(event: KeyboardEvent) {
			// Leave browser shortcuts (e.g. Ctrl+L) alone.
			if (event.ctrlKey || event.metaKey || event.altKey) return;
			const shortcut = shortcutList.find((s) => s.key === event.key);
			if (shortcut && shortcut.action) {
				event.preventDefault();
				shortcut.action();
			}
		}

		window.addEventListener('keydown', handleKeyDown);

		return {
			destroy() {
				window.removeEventListener('keydown', handleKeyDown);
			}
		};
	}

	// Define your shortcut list
	const shortcutList = $derived([
		{
			key: 'ArrowRight',
			action: next
		},
		{
			key: 'ArrowLeft',
			action: back
		},
		{
			key: ' ',
			action: pause
		},
		{
			key: 'i',
			action: showInfo
		},
		...(actionsEnabled
			? [
					{ key: 'l', action: () => like?.() },
					{ key: 'L', action: () => like?.() },
					{ key: 'd', action: () => dislike?.() },
					{ key: 'D', action: () => dislike?.() }
				]
			: [])
	]);
</script>

<svelte:window use:shortcuts={shortcutList} />

<!-- With frame actions the whole photo area takes the gestures; without, this wrapper does not
     exist for layout or events (display: contents) and the controls behave as before. -->
<div
	class={actionsEnabled
		? `frame-gestures absolute inset-0 z-100 select-none ${infoVisible ? 'pointer-events-none' : ''}`
		: 'contents'}
	role="presentation"
	onpointerdown={onPointerDown}
	onpointermove={onPointerMove}
	onpointerup={onPointerUp}
	onpointercancel={onPointerCancel}
	oncontextmenu={(event) => {
		if (actionsEnabled) event.preventDefault();
	}}
>
	{#if overlayVisible}
		<div class="inset-0 z-100 grid h-full w-full grid-cols-3 gap-2 {infoVisible ? 'hidden' : ''}">
			<div id="overlayback" class="group grid place-items-center">
				<button
					class="opacity-0 group-hover:opacity-100 text-frame-primary"
					onclick={() => tap(back)}
					><Icon
						title="Back"
						class="max-h-[min(10rem,33vh)] max-w-[min(10rem,33vh)] h-[33vh] w-[33vw]top"
						path={mdiChevronLeft}
						size=""
					/></button
				>
			</div>

			<div class="grid grid-rows-3 gap-2">
				<div id="overlayInfo" class="group grid place-items-center">
					<button
						class="opacity-0 hover:opacity-100 text-frame-primary"
						onclick={() => tap(showInfo)}
						><Icon
							title="Info"
							class="max-h-[min(10rem,33vh)] max-w-[min(10rem,33vh)] h-[33vh] w-[33vw]top"
							path={mdiInformationOutline}
							size=""
						/></button
					>
				</div>

				<div id="overlaypause" class="group grid place-items-center">
					<button
						onclick={() => tap(pause)}
						class="opacity-0 group-hover:opacity-100 text-frame-primary"
					>
						<Icon
							class="max-h-[min(10rem,33vh)] max-w-[min(10rem,33vh)] h-[33vh] w-[33vw]"
							title={status == ProgressBarStatus.Paused ? 'Play' : 'Pause'}
							path={status == ProgressBarStatus.Paused ? mdiPlay : mdiPause}
							size=""
						/>
					</button>
				</div>

				<div class="group grid place-items-center">
					<!-- <button class="opacity-0 hover:opacity-100 text-frame-primary"> </button> -->
				</div>
			</div>

			<div id="overlaynext" class="group grid place-items-center">
				<button
					class="opacity-0 group-hover:opacity-100 text-frame-primary"
					onclick={() => tap(next)}
					><Icon
						title="Next"
						class="max-h-[min(10rem,33vh)] max-w-[min(10rem,33vh)] h-[33vh] w-[33vw]top"
						path={mdiChevronRight}
						size=""
					/>
				</button>
			</div>
		</div>
	{/if}
</div>

<style>
	/* The Android app shows this page in a WebView: no text selection, callout or double-tap zoom. */
	.frame-gestures {
		-webkit-touch-callout: none;
		-webkit-user-select: none;
		user-select: none;
		touch-action: manipulation;
	}
</style>
