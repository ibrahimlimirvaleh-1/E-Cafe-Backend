"""Yalnız lokal Linux Docker üçün təsdiqlənmiş iki immutable recovery image-i hazırlayır."""
import argparse
import json
from restore_local import Docker, POSTGRES_IMAGE, MINIO_IMAGE


def main():
    """Explicit --pull yoxdursa yalnız yoxlayır; başqa tag, mirror və remote context qəbul olunmur."""
    parser=argparse.ArgumentParser()
    parser.add_argument('--docker',required=True)
    parser.add_argument('--pull',action='store_true')
    args=parser.parse_args()
    try:
        docker=Docker(args.docker)
        images=[{'reference':reference,'imageId':docker.image(reference,pull=args.pull)} for reference in [POSTGRES_IMAGE,MINIO_IMAGE]]
        print(json.dumps({'status':'approved_images_verified','context':docker.context,'images':images}))
        return 0
    except Exception as error:
        fixed={'approved_image_not_cached','local_docker_command_failed','local_docker_required',
               'docker_environment_override_not_allowed','local_linux_amd64_engine_required','wrong_minio_version'}
        print(json.dumps({'status':'image_preparation_not_verified','reason':str(error) if type(error) is ValueError and str(error) in fixed else 'details_withheld'}))
        return 1


if __name__=='__main__':raise SystemExit(main())
