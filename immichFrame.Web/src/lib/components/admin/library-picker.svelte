<script lang="ts">
	import { mdiClose } from '@mdi/js';
	import { Button, IconButton, Input, Text } from '@immich/ui';
	import type { AnyFieldDef, PickerItem } from './admin-fields';
	import SettingField from './setting-field.svelte';

	interface Props {
		// The guid-list field this picker edits; also drives the paste-IDs fallback.
		field: AnyFieldDef;
		target: Record<string, unknown>;
		// null while the library is not loaded (no URL/key yet, loading, or failed)
		items: PickerItem[] | null;
		noun: string;
		plural?: string;
		// Items without a name (unnamed face clusters) are only listed on request.
		unnamedLabel?: string;
	}

	let { field, target, items, noun, plural = noun + 's', unnamedLabel }: Props = $props();

	const MAX_RESULTS = 50;
	// Unique per instance: every account card has its own pickers.
	const uid = $props.id();

	let idField = $derived({
		...field,
		help: [field.help, 'One ID per line.'].filter(Boolean).join(' ')
	});

	let query = $state('');
	let showUnnamed = $state(false);
	let editIds = $state(false);

	let selected: string[] = $derived(
		Array.isArray(target[field.key]) ? (target[field.key] as string[]) : []
	);
	let selectedSet = $derived(new Set(selected.map((id) => id.toLowerCase())));
	let byId = $derived(new Map((items ?? []).map((item) => [item.id.toLowerCase(), item])));

	let matches = $derived.by(() => {
		if (!items) return [];
		const q = query.trim().toLowerCase();
		return items.filter((item) => {
			if (!item.name) return showUnnamed && !q;
			return !q || item.name.toLowerCase().includes(q);
		});
	});

	let unnamedCount = $derived((items ?? []).filter((item) => !item.name).length);

	function label(item: PickerItem | undefined, id: string) {
		if (!item) return `Unknown ${noun} (${id.substring(0, 8)}…)`;
		return item.name || unnamedLabel || `Unnamed ${noun}`;
	}

	function formatCount(count: number | null | undefined) {
		if (count === null || count === undefined) return '';
		return `${count.toLocaleString()} ${count === 1 ? 'photo' : 'photos'}`;
	}

	function toggle(id: string) {
		const key = id.toLowerCase();
		target[field.key] = selectedSet.has(key)
			? selected.filter((existing) => existing.toLowerCase() !== key)
			: [...selected, id];
	}

	function remove(id: string) {
		target[field.key] = selected.filter((existing) => existing !== id);
	}
</script>

{#snippet modeToggle()}
	<Button size="tiny" variant="ghost" color="secondary" onclick={() => (editIds = !editIds)}>
		{editIds ? 'Pick from list' : 'Edit IDs'}
	</Button>
{/snippet}

{#if !items || editIds}
	<!-- Library not loaded, or the user asked for raw IDs: the plain one-ID-per-line field. -->
	<SettingField field={idField} {target} />
	{#if items}
		<div class="-mt-2 mb-2 flex justify-end">{@render modeToggle()}</div>
	{/if}
{:else}
	<div class="mb-4" role="group" aria-labelledby="{uid}-label">
		<div class="mb-1 flex items-center justify-between gap-2">
			<span id="{uid}-label" class="text-sm font-medium">{field.label}</span>
			{@render modeToggle()}
		</div>

		{#if selected.length}
			<ul class="mb-2 flex flex-wrap gap-2" aria-label="Selected {plural}">
				{#each selected as id (id)}
					{@const item = byId.get(id.toLowerCase())}
					<li
						class="flex items-center gap-1 rounded-full border py-0.5 pr-1 pl-3 text-sm {item
							? 'border-gray-300 dark:border-gray-600'
							: 'border-danger text-danger'}"
						title={item ? id : `${id} is not in this account. It may have been deleted.`}
					>
						<span>{label(item, id)}</span>
						{#if item?.count != null}
							<span class="text-xs opacity-60">· {item.count.toLocaleString()}</span>
						{/if}
						<IconButton
							icon={mdiClose}
							size="tiny"
							shape="round"
							variant="ghost"
							color="secondary"
							aria-label="Remove {label(item, id)}"
							onclick={() => remove(id)}
						/>
					</li>
				{/each}
			</ul>
		{:else}
			<Text size="small" color="muted" class="mb-2 block">None selected.</Text>
		{/if}

		<Input placeholder="Search {plural}…" aria-label="Search {plural}" bind:value={query} />
		{#if unnamedLabel && unnamedCount > 0}
			<label class="mt-2 flex items-center gap-2 text-sm">
				<input type="checkbox" bind:checked={showUnnamed} />
				Also list {unnamedCount} unnamed
			</label>
		{/if}
		<ul
			class="mt-2 max-h-64 overflow-y-auto rounded-lg border border-gray-200 dark:border-gray-700"
			aria-label="Available {plural}"
		>
			{#each matches.slice(0, MAX_RESULTS) as item (item.id)}
				{@const checked = selectedSet.has(item.id.toLowerCase())}
				<li>
					<button
						type="button"
						class="flex w-full items-center justify-between gap-3 px-3 py-2 text-left text-sm hover:bg-gray-100 dark:hover:bg-gray-800 {checked
							? 'font-semibold'
							: ''}"
						aria-pressed={checked}
						onclick={() => toggle(item.id)}
					>
						<span class="flex items-center gap-2">
							<span aria-hidden="true" class="w-4">{checked ? '✓' : ''}</span>
							<span>{label(item, item.id)}</span>
							{#if item.note}
								<span class="text-xs opacity-60">{item.note}</span>
							{/if}
						</span>
						<span class="shrink-0 text-xs opacity-60">{formatCount(item.count)}</span>
					</button>
				</li>
			{:else}
				<li class="px-3 py-2 text-sm opacity-60">
					{query ? `No ${plural} match “${query}”.` : `No ${plural} found.`}
				</li>
			{/each}
			{#if matches.length > MAX_RESULTS}
				<li class="px-3 py-2 text-xs opacity-60">
					Showing {MAX_RESULTS} of {matches.length}. Type to narrow down.
				</li>
			{/if}
		</ul>
		{#if field.help}
			<!-- Plain Text: HelperText renders nothing outside a Field. -->
			<Text size="small" color="muted" class="mt-1 block">{field.help}</Text>
		{/if}
	</div>
{/if}
