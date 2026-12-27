import { fetchWithIdleTimeout } from './wind-transfer.mjs';

// Official Toy SDK. The host selects the author and account from the current container.
// No third-party scripts, game-specific account IDs or credentials are bundled.
const sdkUrl = 'https://s1.hdslb.com/bfs/seed/toy/app/sdk/toy-sdk.js';
const invalid = () => Object.assign(new Error('Invalid Toy argument or response'), { type: 'invalid_param' });
const unavailable = type => Object.assign(new Error(type), { type });
const validKey = key => typeof key === 'string' && /^(?!__)[a-zA-Z0-9_-]{1,128}$/.test(key);
const validScore = score => Number.isInteger(score) && score >= -16777216 && score <= 16777215;
const validBoard = board => Number.isInteger(board) && board >= 1 && board <= 5;
const validPeriod = period => ['all', 'month', 'week', 'day'].includes(period);
const validLimit = limit => Number.isInteger(limit) && limit >= 1 && limit <= 100;
const validSlot = id => typeof id === 'string' && /^st_[a-z0-9]{16}$/.test(id);
const bytes = value => new TextEncoder().encode(value).length;
const consent = new Set(['submitScore', 'getUserProfile', 'getIdentityToken', 'getAnnualReport',
    'saveImageToAlbum', 'saveMediaToAlbum', 'sharePicture', 'share', 'openChargePanel', 'llmChat']);
const media = new Set(['requestCamera', 'requestMicrophone']);
function validateItems(items) {
    if (!items || typeof items !== 'object' || Array.isArray(items) || Object.keys(items).length > 128) throw invalid();
    for (const [key, value] of Object.entries(items))
        if (!validKey(key) || typeof value !== 'string' || bytes(value) > 1024) throw invalid();
    return items;
}
function validateKeys(keys, removing = false) {
    if (!Array.isArray(keys) || (removing && !keys.length) || !keys.every(validKey)) throw invalid();
    return keys;
}

async function within(promise, ms) {
    let timer;
    try {
        return await Promise.race([promise, new Promise((_, reject) => {
            timer = setTimeout(() => reject(unavailable('timeout')), ms);
        })]);
    } finally {
        clearTimeout(timer);
    }
}

// Share concurrent loads. A later user-initiated retry may recover after a network failure.
let loading;
export async function loadToy() {
    if (globalThis.toy) return globalThis.toy;
    if (typeof document === 'undefined' || ['localhost', '127.0.0.1', '[::1]'].includes(location.hostname))
        return null;
    loading ??= within(new Promise(resolve => {
        const script = document.createElement('script');
        script.src = sdkUrl;
        script.async = true;
        script.onload = () => resolve(globalThis.toy ?? null);
        script.onerror = () => { script.remove(); resolve(null); };
        document.head.append(script);
    }), 6000).catch(() => null);
    const pending = loading;
    const sdk = await pending;
    if (!sdk && loading === pending) loading = undefined;
    return sdk;
}

// Toy filters unknown file extensions. Keep WindEngine's logical paths and cache keys stable.
export function fetchToyAsset(url, options) {
    // The unpackaged site uses the engine names. Only the publication step maps them.
    if (!new URL(import.meta.url).pathname.endsWith('.js')) return fetchWithIdleTimeout(url, options);
    const asset = new URL(url);
    asset.pathname = asset.pathname.replace(/\.(bundle|catalog|list)$/, '.bin');
    return fetchWithIdleTimeout(asset, options);
}

export class ToyClient {
    #sdk;
    #support = new Map();
    #ranks = new Map();
    #retryAt = 0;
    #delay = 2000;

    constructor(sdk) { this.#sdk = sdk; }

    async supports(name) {
        if (typeof name !== 'string' || !name) return false;
        const sdk = this.#sdk ??= await loadToy();
        if (typeof sdk?.[name.split('.')[0]] !== 'function' || typeof sdk.isSupport !== 'function') return false;
        if (!this.#support.has(name)) {
            const check = Promise.resolve().then(() => sdk.isSupport(name));
            this.#support.set(name, within(check, 4000).then(value => value === true).catch(() => {
                this.#support.delete(name);
                return false;
            }));
        }
        return this.#support.get(name);
    }

    async #call(name, ...args) {
        const ability = name === 'navigate' ? 'navigate.' + args[0].type : name;
        if (!await this.supports(ability)) throw unavailable('unsupported');
        // Always release previously granted media, even during a cooldown.
        if (name !== 'stopMedia' && Date.now() < this.#retryAt) throw unavailable('rate_limited');
        try {
            const pending = this.#sdk[name](...args);
            // An authorization dialog can outlive a normal data read. Never abandon a live stream.
            const result = media.has(name) ? await pending : await within(pending, consent.has(name) ? 60000 : 10000);
            if (Date.now() >= this.#retryAt) this.#delay = 2000;
            return result;
        } catch (error) {
            if (error?.code === 307044 || error?.type === 'rate_limited' || error?.llmCode === 'rate_limited') {
                this.#retryAt = Date.now() + this.#delay;
                this.#delay = Math.min(60000, this.#delay * 2);
                throw unavailable('rate_limited');
            }
            throw error;
        }
    }

    getAuthorRelation() { return this.#call('getAuthorRelation'); }
    getAuthorProfile() { return this.#call('getAuthorProfile'); }
    getAuthorVideos(request) { return this.#call('getAuthorVideos', request); }
    getAuthorVideoRange(request = {}) { return this.#call('getAuthorVideoRange', request); }
    getVideoUserActions(request) { return this.#call('getVideoUserActions', request); }
    getAnnualReport(edition) { return this.#call('getAnnualReport', { edition }); }
    getTribeeMembership(tribeeId) { return this.#call('getTribeeMembership', { tribeeId }); }
    getUserProfile() { return this.#call('getUserProfile'); }
    getIdentityToken() { return this.#call('getIdentityToken'); }
    getChargeUnlock(minPrice) { return this.#call('getChargeUnlock', { minPrice }); }
    openChargePanel(minPrice) { return this.#call('openChargePanel', { minPrice }); }

    // Toy exposes no common account ID in these two profiles. This is only for UI routing,
    // never for granting entitlements. Require consent, fetch fresh data and retain neither profile.
    async isCurrentUserAuthor() {
        const [user, author] = await Promise.all([this.getUserProfile(), this.getAuthorProfile()]);
        if (author?.status !== 'ok') throw unavailable(author?.status || 'unavailable');
        const profile = author.data;
        if (typeof profile?.nickname !== 'string' || !profile.nickname.trim() ||
            typeof user?.nickname !== 'string' || !user.nickname.trim()) throw invalid();
        if (profile.nickname !== user.nickname) return false;
        // Avatar CDN subdomains, URL schemes and image resizing suffixes may differ.
        if (profile.avatar && user.avatar) {
            const avatarPath = url => new URL(url, 'https://www.bilibili.com/').pathname.split('@')[0];
            if (typeof profile.avatar !== 'string' || typeof user.avatar !== 'string') throw invalid();
            return avatarPath(profile.avatar) === avatarPath(user.avatar);
        }
        return true;
    }

    async isFollowingAuthor() {
        const relation = await this.getAuthorRelation();
        if (relation?.status !== 'ok') {
            const status = relation?.status;
            throw unavailable(['unauthorized', 'unsupported', 'not_logged_in'].includes(status) ? status : 'unavailable');
        }
        if (typeof relation.data?.isFollowing !== 'boolean') throw invalid();
        return relation.data.isFollowing;
    }

    async getCloudStorage(keys = []) {
        return validateItems(await this.#call('getCloudStorage', validateKeys(keys)));
    }
    async setCloudStorage(items) { await this.#call('setCloudStorage', validateItems(items)); }
    async removeCloudStorage(keys) { await this.#call('removeCloudStorage', validateKeys(keys, true)); }
    async getSharedStorage(id, keys = []) {
        if (!validSlot(id)) throw invalid();
        return validateItems(await this.#call('getSharedStorage', id, validateKeys(keys)));
    }
    async setSharedStorage(id, items) {
        if (!validSlot(id)) throw invalid();
        await this.#call('setSharedStorage', id, validateItems(items));
    }
    async removeSharedStorage(id, keys) {
        if (!validSlot(id)) throw invalid();
        await this.#call('removeSharedStorage', id, validateKeys(keys, true));
    }
    async read(key) {
        const items = await this.getCloudStorage([key]);
        return Object.hasOwn(items, key) ? items[key] : null;
    }
    async write(key, value) {
        if (!validKey(key)) throw invalid();
        await this.setCloudStorage({ [key]: value });
    }

    async submit(board, score, scoreNote) {
        if (!validBoard(board) || !validScore(score) || (scoreNote != null &&
            (typeof scoreNote !== 'string' || [...scoreNote].length > 200))) throw invalid();
        const result = await this.#call('submitScore', scoreNote ? { board, score, scoreNote } : { board, score });
        if (!validScore(result?.score)) throw invalid();
        this.#ranks.clear();
        return result.score;
    }
    async clearScore(boards) {
        if (!Array.isArray(boards) || !boards.length || !boards.every(validBoard)) throw invalid();
        await this.#call('clearScore', { boards });
        this.#ranks.clear();
    }
    getRankList(request) { return this.#call('getRankList', request); }
    getRankInfo(request) { return this.#call('getRankInfo', request); }
    getMyRank(request) { return this.#call('getMyRank', request); }

    async leaderboard(board, period = 'all', limit = 10) {
        if (!validBoard(board) || !validPeriod(period) || !validLimit(limit)) throw invalid();
        const key = [board, period, limit].join('/');
        const previous = this.#ranks.get(key);
        if (previous?.until > Date.now()) return previous.promise;
        const query = async () => {
            const rows = await this.getRankList({ board, period, limit });
            if (!Array.isArray(rows)) throw invalid();
            const validRank = row => Number.isInteger(row?.rank) && row.rank > 0 && validScore(row.score);
            const list = rows.slice(0, limit).filter(validRank).map(({ rank, nickname, score }) =>
                ({ rank, nickname: typeof nickname === 'string' ? nickname : '', score }));
            // Public scores work even when the player is signed out.
            const mine = await this.getMyRank({ board, period }).catch(() => null);
            return { list, mine: mine?.ranked === true && validRank(mine) ? mine : null };
        };
        const entry = { until: Infinity, promise: query() };
        this.#ranks.set(key, entry);
        try {
            const result = await entry.promise;
            entry.until = Date.now() + 15000;
            return result;
        } catch (error) {
            if (this.#ranks.get(key) === entry) this.#ranks.delete(key);
            throw error;
        }
    }

    // Calls that request consent or open a native view are never made at startup.
    navigate(type, id, extra) { return this.#call('navigate', extra ? { type, id, extra } : { type, id }); }
    share(path = 'index.html') { return this.#call('share', { path }); }
    getQrCode(path = 'index.html', size = 320) { return this.#call('getQrCode', { path, size }); }
    sharePicture(image) { return this.#call('sharePicture', image); }
    saveImageToAlbum(image) { return this.#call('saveImageToAlbum', image); }
    async saveMediaToAlbum(media) {
        if (media?.type !== 'image' || await this.supports('saveMediaToAlbum'))
            return this.#call('saveMediaToAlbum', media);
        // Older App versions can still save images through the original album API.
        const { url, base64Data, blob, hintMsg } = media;
        if (!url && !base64Data && !blob) throw invalid();
        const image = hintMsg ? { hintMsg } : {};
        if (url) image.url = url;
        else if (base64Data) image.base64Data = base64Data;
        else {
            if (blob.size > 5 * 1024 * 1024) throw invalid();
            image.base64Data = await new Promise((resolve, reject) => {
                const reader = new FileReader();
                reader.onload = () => resolve(reader.result);
                reader.onerror = () => reject(reader.error);
                reader.readAsDataURL(blob);
            });
        }
        return this.saveImageToAlbum(image);
    }
    closeBrowser() { return this.#call('closeBrowser'); }
    requestCamera(facingMode = 'user') { return this.#call('requestCamera', { facingMode }); }
    requestMicrophone() { return this.#call('requestMicrophone'); }
    stopMedia(stream) { return this.#call('stopMedia', stream); }
    getContainerState() { return this.#call('getContainerState'); }
    setContainerMode(mode) { return this.#call('setContainerMode', mode); }
    getPlayerState() { return this.#call('getPlayerState'); }
    setPlayerState(state) { return this.#call('setPlayerState', state); }
    llmChat(request) { return this.#call('llmChat', request); }

    async checkInputSafety(text, scene) {
        if (typeof text !== 'string' || !text || bytes(text) > 16384 ||
            (scene != null && !/^[a-zA-Z0-9_.:-]{1,64}$/.test(scene))) throw invalid();
        const result = await this.#call('checkInputSafety', scene ? { text, scene } : { text });
        // A failed or contradictory check must not authorize display.
        if (result?.status === 'ok' && result.passed === true) return 'ok';
        return result?.status === 'rejected' ? 'rejected' : 'unavailable';
    }

    // Subscriptions must be safe to dispose before the async capability check finishes.
    #listen(name, listener, ability = name) {
        let closed = false, unsubscribe;
        this.supports(ability).then(supported => {
            if (closed || !supported || typeof this.#sdk[name] !== 'function') return;
            unsubscribe = this.#sdk[name](value => { if (!closed) listener(value); });
        }).catch(() => {}); // Older app versions do not expose every event.
        return () => {
            if (closed) return;
            closed = true;
            unsubscribe?.();
        };
    }

    onPageClose(listener) { return this.#listen('onPageClose', listener); }
    onPlayerChange(listener) { return this.#listen('onPlayerChange', listener); }
    onContainerChange(listener) { return this.#listen('onContainerChange', listener); }
    onChargeUnlockChange(listener) { return this.#listen('onChargeUnlockChange', listener, 'getChargeUnlock'); }

    watchSafeArea(apply) {
        let received = false, closed = false;
        const update = ({ safeArea } = {}) => {
            if (closed || !['top', 'right', 'bottom', 'left'].every(edge =>
                Number.isFinite(safeArea?.[edge]) && safeArea[edge] >= 0)) return;
            received = true;
            apply(safeArea);
        };
        const stop = this.onContainerChange(update);
        this.getContainerState().then(value => {
            if (!received) update(value);
        }).catch(() => {}); // CSS env() still works outside the App.
        return () => { closed = true; stop(); };
    }
}

// One SDK, rate limiter and rank cache per toy document.
export const toyClient = new ToyClient();
