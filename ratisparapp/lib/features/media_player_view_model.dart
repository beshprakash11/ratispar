import 'package:just_audio/just_audio.dart';
import 'package:video_player/video_player.dart';

import '../core/api_repository.dart';

class MediaPlayerViewModel {
  MediaPlayerViewModel(this._repository, this._id, this._isVideo);

  final ApiRepository _repository;
  final String _id;
  final bool _isVideo;
  bool _disposed = false;
  VideoPlayerController? video;
  AudioPlayer? audio;
  late final ready = _open();

  Future<void> _open() async {
    final url = await _repository.mediaUrl(_id);
    if (_disposed) return;
    if (_isVideo) {
      final player = video = VideoPlayerController.networkUrl(Uri.parse(url));
      await player.initialize();
    } else {
      final player = audio = AudioPlayer();
      await player.setUrl(url);
    }
  }

  void dispose() {
    _disposed = true;
    video?.dispose();
    audio?.dispose();
  }
}
