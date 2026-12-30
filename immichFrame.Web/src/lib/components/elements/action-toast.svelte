<script lang="ts">
	import { fade } from 'svelte/transition';

	interface Props {
		message: string;
		error?: boolean;
		// Shows an Undo button when given
		undo?: () => void;
	}

	let { message, error = false, undo }: Props = $props();
</script>

<div
	class="fixed bottom-10 left-1/2 z-[1100] flex max-w-[min(40rem,90vw)] -translate-x-1/2 items-center gap-4 rounded-xl px-5 py-3 text-base shadow-lg backdrop-blur-sm {error
		? 'bg-red-900/85 text-white'
		: 'bg-black/75 text-white'}"
	role="status"
	aria-live="polite"
	transition:fade={{ duration: 150 }}
>
	<span>{message}</span>
	{#if undo}
		<button
			class="shrink-0 rounded-md px-2 py-1 font-semibold text-frame-primary uppercase hover:bg-white/10"
			onclick={undo}
		>
			Undo
		</button>
	{/if}
</div>
