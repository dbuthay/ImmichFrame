<script lang="ts">
	import { mdiHeart, mdiHeartOutline } from '@mdi/js';
	import Icon from './icon.svelte';

	interface Props {
		// Filled for a like, outlined for an unlike
		liked: boolean;
		// Horizontal center, in percent of the screen width
		left?: number;
	}

	let { liked, left = 50 }: Props = $props();
</script>

<!-- Shown once per like: re-mount it (e.g. with {#key}) to play it again. -->
<div
	class="like-heart pointer-events-none fixed top-1/2 z-[1100] text-white"
	style="left: {left}%;"
>
	<Icon
		path={liked ? mdiHeart : mdiHeartOutline}
		title={liked ? 'Liked' : 'Unliked'}
		size=""
		class="h-[min(12rem,30vh)] w-[min(12rem,30vh)] drop-shadow-[0_0_12px_rgba(0,0,0,0.6)]"
	/>
</div>

<style>
	.like-heart {
		opacity: 0;
		transform: translate(-50%, -50%) scale(0.6);
		animation: like-heart 900ms ease-out forwards;
	}

	@keyframes like-heart {
		0% {
			opacity: 0;
			transform: translate(-50%, -50%) scale(0.6);
		}
		25% {
			opacity: 0.95;
			transform: translate(-50%, -50%) scale(1.1);
		}
		60% {
			opacity: 0.95;
			transform: translate(-50%, -50%) scale(1);
		}
		100% {
			opacity: 0;
			transform: translate(-50%, -50%) scale(1);
		}
	}

	@media (prefers-reduced-motion: reduce) {
		.like-heart {
			animation-name: like-heart-fade;
		}

		@keyframes like-heart-fade {
			0%,
			60% {
				opacity: 0.95;
				transform: translate(-50%, -50%);
			}
			100% {
				opacity: 0;
				transform: translate(-50%, -50%);
			}
		}
	}
</style>
