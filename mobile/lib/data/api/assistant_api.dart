// ONLINE: §7.12 the assistant — one spoken sentence, one answer.

import 'dart:typed_data';

import 'api_client.dart';
import 'failure.dart';

/// What §7.12 answered. [message] is written by the server from what it
/// really did, and is always fit to show.
class AssistantReply {
  const AssistantReply({
    required this.status,
    required this.message,
    this.transcript,
    this.wroteRating = false,
    this.confirmation,
    this.contextToken,
  });

  factory AssistantReply.fromJson(Map<String, dynamic> json) {
    final confirmation = json['confirmation'] as Map<String, dynamic>?;
    return AssistantReply(
      status: json['status'] as String,
      message: json['message'] as String,
      transcript: json['transcript'] as String?,
      wroteRating: json['rating'] != null,
      confirmation: confirmation == null
          ? null
          : AssistantConfirmation.fromJson(confirmation),
      contextToken: json['contextToken'] as String?,
    );
  }

  static const String completed = 'completed';
  static const String confirmationRequired = 'confirmation_required';

  final String status;
  final String message;

  /// What was heard. Shown, so a mishearing looks like one.
  final String? transcript;

  final bool wroteRating;

  /// Set when nothing has been written yet and the user has to say whether
  /// they really ate the dish.
  final AssistantConfirmation? confirmation;

  /// What the assistant is asking about, when it asked something back.
  ///
  /// Sent with the next sentence so the answer is understood as an answer.
  /// Without it the server sees a bare "Phở bò" and has to guess from the
  /// words alone — measured once on a live run, the model read it as "what
  /// did I eat" and reported that the dish had been eaten, which was true
  /// and not what was asked.
  ///
  /// Carries no authority: it says what the question was, nothing more.
  final String? contextToken;
}

class AssistantConfirmation {
  const AssistantConfirmation({
    required this.token,
    required this.date,
    required this.rating,
  });

  factory AssistantConfirmation.fromJson(Map<String, dynamic> json) =>
      AssistantConfirmation(
        token: json['token'] as String,
        date: DateTime.parse(json['date'] as String),
        rating: (json['rating'] as num).toInt(),
      );

  /// Signed by the server and opaque here. Sending it twice is harmless.
  final String token;
  final DateTime date;
  final int rating;
}

class AssistantApi {
  const AssistantApi(this._client);

  final ApiClient _client;

  /// Longer than [ApiClient.timeout]: the server makes two model calls of up
  /// to eight seconds each. Giving up earlier would report a failure for a
  /// rating that is about to be stored.
  static const Duration timeout = Duration(seconds: 20);

  /// §7.12.2. [requestId] is one per sentence spoken, and the **same** one
  /// when the same recording is sent again.
  /// [contextToken] is the one from the clarification being answered, when
  /// the assistant has just asked something.
  Future<AssistantReply> speak({
    required String requestId,
    required Uint8List wav,
    String? contextToken,
  }) async {
    final json = await _client.postFile(
      '/ai/voice-command',
      field: 'audio',
      filename: 'command.wav',
      bytes: wav,
      fields: {
        'requestId': requestId,
        'contextToken': ?contextToken,
      },
      timeout: timeout,
    );
    return parsed(() => AssistantReply.fromJson(json));
  }

  /// §7.12.1, the second half: the user pressed "Đã ăn".
  Future<AssistantReply> confirm(String token) async {
    final json = await _client.post(
      '/ai/text-command',
      body: {'confirmationToken': token},
    );
    return parsed(() => AssistantReply.fromJson(json));
  }
}
