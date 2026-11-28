using System.Collections.Generic;

namespace WindEngine
{
    public sealed class NullMusicInterface : MusicInterface
    {
        private readonly HashSet<int> loadedSongs = [];
        public override void UnloadMusic(int songId)
        {
            this.loadedSongs.Remove(songId);
        }

        public override void UnloadAllMusic()
        {
            this.loadedSongs.Clear();
        }

        public override bool HasMusic(int songId)
        {
            return this.loadedSongs.Contains(songId);
        }

        public override int GetFreeMusicId()
        {
            for (int i = 0; i < 2048; i++)
            {
                if (!this.loadedSongs.Contains(i))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
