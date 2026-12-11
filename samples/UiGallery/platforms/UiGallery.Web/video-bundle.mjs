export function bindGalleryVideoBundle(host, gallery) {
    const leases = new Map();
    gallery.prepareVideoBundle = async id => {
        try {
            const lease = host.retainBundle('wind-assets/UiGallery.Media.catalog', 'video');
            leases.set(id, lease);
            await lease.ready;
            return '';
        } catch (error) {
            gallery.releaseVideoBundle(id);
            return String(error);
        }
    };
    gallery.releaseVideoBundle = id => {
        const lease = leases.get(id);
        leases.delete(id);
        lease?.release();
    };
    return () => {
        for (const id of leases.keys()) gallery.releaseVideoBundle(id);
    };
}
