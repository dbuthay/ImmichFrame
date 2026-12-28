<script lang="ts">
	import { onMount } from 'svelte';
	import { mdiConnection, mdiDelete, mdiRefresh } from '@mdi/js';
	import { Alert, Button, Card, CardBody, CardHeader, CardTitle, Text } from '@immich/ui';
	import * as adminApi from '$lib/services/admin';
	import type { AccountLibraryDto, ServerAccountSettings } from '$lib/immichFrameApi';
	import {
		accountAlbumField,
		accountExcludedAlbumField,
		accountFields,
		accountPeopleField,
		type PickerItem
	} from './admin-fields';
	import SettingField from './setting-field.svelte';
	import LibraryPicker from './library-picker.svelte';

	interface Props {
		account: ServerAccountSettings;
		index: number;
		onremove: () => void;
	}

	let { account, index, onremove }: Props = $props();

	let library = $state<AccountLibraryDto | null>(null);
	let libraryLoading = $state(false);
	let libraryError = $state('');

	let albumItems: PickerItem[] | null = $derived(
		library?.albums?.map((album) => ({
			id: album.id ?? '',
			name: album.name ?? '',
			count: album.assetCount,
			note: album.shared ? 'shared' : undefined
		})) ?? null
	);
	let peopleItems: PickerItem[] | null = $derived(
		library?.people?.map((person) => ({
			id: person.id ?? '',
			name: person.name ?? '',
			count: person.assetCount,
			note: person.isHidden ? 'hidden' : undefined
		})) ?? null
	);

	let canLoadLibrary = $derived(
		!!account.immichServerUrl && !!(account.apiKey || account.apiKeyFile)
	);

	// Saved accounts have everything needed, so offer names right away.
	onMount(() => {
		if (canLoadLibrary) loadLibrary();
	});

	async function loadLibrary() {
		libraryLoading = true;
		libraryError = '';
		try {
			const res = await adminApi.getAccountLibrary(
				$state.snapshot(account) as ServerAccountSettings
			);
			if (res.status == 200) {
				library = res.data;
			} else {
				// Don't keep offering a list the current URL/key can no longer load.
				library = null;
				const data = res.data as { detail?: string } | string | null;
				libraryError =
					(typeof data === 'object' && data?.detail) || 'Could not load albums and people.';
			}
		} catch {
			library = null;
			libraryError = 'Could not load albums and people. Is the server reachable?';
		} finally {
			libraryLoading = false;
		}
	}

	let testing = $state(false);
	let testResult: { success: boolean; message: string } | null = $state(null);

	async function test() {
		testing = true;
		testResult = null;
		try {
			const res = await adminApi.testAccount($state.snapshot(account) as ServerAccountSettings);
			if (res.status == 200) {
				testResult = { success: res.data.success ?? false, message: res.data.message ?? '' };
				if (testResult.success && !library) loadLibrary();
			} else {
				testResult = { success: false, message: 'Test request failed' };
			}
		} catch {
			testResult = { success: false, message: 'Test request failed' };
		} finally {
			testing = false;
		}
	}
</script>

<Card>
	<CardHeader>
		<div class="flex items-center justify-between">
			<CardTitle>Account {index + 1}</CardTitle>
			<Button
				leadingIcon={mdiDelete}
				variant="outline"
				color="danger"
				size="small"
				onclick={onremove}
			>
				Remove
			</Button>
		</div>
	</CardHeader>
	<CardBody>
		<div class="grid gap-x-8 sm:grid-cols-2">
			{#each accountFields as field (field.key)}
				<SettingField {field} target={account as Record<string, unknown>} />
			{/each}
		</div>

		<div class="mt-2 border-t border-gray-200 pt-4 dark:border-gray-700">
			<div class="mb-3 flex items-center justify-between gap-2">
				<Text size="small" color="muted">
					{#if libraryLoading}
						Loading albums and people…
					{:else if library}
						{library.albums?.length ?? 0} albums, {library.people?.filter((p) => p.name).length ??
							0} named people
					{:else if !canLoadLibrary}
						Enter the server URL and API key to pick albums and people by name.
					{:else}
						Albums and people are not loaded.
					{/if}
				</Text>
				<Button
					leadingIcon={mdiRefresh}
					variant="outline"
					color="secondary"
					size="small"
					loading={libraryLoading}
					disabled={!canLoadLibrary}
					onclick={loadLibrary}
				>
					{library ? 'Reload' : 'Load albums & people'}
				</Button>
			</div>
			{#if libraryError}
				<Alert color="danger" class="mb-3">{libraryError}</Alert>
			{/if}
			<LibraryPicker
				field={accountAlbumField}
				target={account as Record<string, unknown>}
				items={albumItems}
				noun="album"
			/>
			<LibraryPicker
				field={accountExcludedAlbumField}
				target={account as Record<string, unknown>}
				items={albumItems}
				noun="album"
			/>
			<LibraryPicker
				field={accountPeopleField}
				target={account as Record<string, unknown>}
				items={peopleItems}
				noun="person"
				plural="people"
				unnamedLabel="Unnamed person"
			/>
		</div>

		<div class="mt-4 flex flex-col gap-3">
			<Button
				leadingIcon={mdiConnection}
				variant="outline"
				color="secondary"
				size="small"
				class="w-fit"
				loading={testing}
				onclick={test}
			>
				{testing ? 'Testing…' : 'Test connection'}
			</Button>
			{#if testResult}
				<Alert color={testResult.success ? 'success' : 'danger'}>{testResult.message}</Alert>
			{/if}
		</div>
	</CardBody>
</Card>
