#!/bin/sh
# Provision fresh key material under predictable test-only identifiers.
set -eu
for arn in "$Operations__SecretChannel__AwsKmsKeyArn" "$Operations__SecretChannel__AwsKmsConnectionKeyArn"; do
  created=$(awslocal kms create-key --tags "TagKey=_custom_id_,TagValue=${arn##*/}" \
    --query KeyMetadata.Arn --output text)
  test "$created" = "$arn"
done
touch /tmp/honua-kms-ready
