import { toyClient } from './wind-toy.mjs';

// Keep JSON at the Bootsharp boundary. Neither reflection nor a game-supplied endpoint is needed.
const json = async promise => JSON.stringify(await promise);
const parse = request => JSON.parse(request);

export function createToyBridge(client = toyClient) {
    return {
        isSupported: ability => client.supports(ability),
        isFollowingAuthor: () => client.isFollowingAuthor(),
        isCurrentUserAuthor: () => client.isCurrentUserAuthor(),
        getAuthorRelation: () => json(client.getAuthorRelation()),
        getAuthorProfile: () => json(client.getAuthorProfile()),
        getAuthorVideos: request => json(client.getAuthorVideos(parse(request))),
        getAuthorVideoRange: request => json(client.getAuthorVideoRange(parse(request))),
        getVideoUserActions: request => json(client.getVideoUserActions(parse(request))),
        getAnnualReport: edition => json(client.getAnnualReport(edition)),
        getUserProfile: () => json(client.getUserProfile()),
        getIdentityToken: () => json(client.getIdentityToken()),
        getTribeeMembership: id => json(client.getTribeeMembership(id)),
        getChargeUnlock: price => json(client.getChargeUnlock(price)),
        openChargePanel: price => client.openChargePanel(price),
        getCloudStorage: keys => json(client.getCloudStorage(parse(keys))),
        setCloudStorage: items => client.setCloudStorage(parse(items)),
        removeCloudStorage: keys => client.removeCloudStorage(parse(keys)),
        getSharedStorage: (id, keys) => json(client.getSharedStorage(id, parse(keys))),
        setSharedStorage: (id, items) => client.setSharedStorage(id, parse(items)),
        removeSharedStorage: (id, keys) => client.removeSharedStorage(id, parse(keys)),
        submitScore: (board, score, note) => client.submit(board, score, note),
        getRankList: (board, period, limit) => json(client.getRankList({ board, period, limit })),
        getRankInfo: (board, period, limit) => json(client.getRankInfo({ board, period, limit })),
        getMyRank: (board, period) => json(client.getMyRank({ board, period })),
        clearScore: board => client.clearScore([board]),
        checkInputSafety: (text, scene) => client.checkInputSafety(text, scene || undefined),
        navigate: (type, id) => client.navigate(type, id),
        share: path => client.share(path),
        getQrCode: (path, size) => json(client.getQrCode(path, size)),
        sharePicture: image => client.sharePicture(parse(image)),
        saveImageToAlbum: image => json(client.saveImageToAlbum(parse(image))),
        saveMediaToAlbum: media => json(client.saveMediaToAlbum(parse(media))),
        closeBrowser: () => client.closeBrowser(),
        getContainerState: () => json(client.getContainerState()),
        setContainerMode: mode => client.setContainerMode(parse(mode)),
        getPlayerState: () => json(client.getPlayerState()),
        setPlayerState: state => client.setPlayerState(parse(state)),
        llmChat: request => json(client.llmChat(parse(request))),
    };
}
