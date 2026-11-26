import 'dart:io';

import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';

ImageProvider<Object> pickedPhotoProvider(String path) {
  if (kIsWeb) return NetworkImage(path);
  return FileImage(File(path));
}
