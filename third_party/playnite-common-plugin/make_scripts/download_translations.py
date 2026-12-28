import os
import shutil
import tempfile
from zipfile import ZipFile
import requests
from crowdin_api import CrowdinClient


def download_translations(main_path, main_ftl, list_ftl=[], update_active_list=True):
    pj = os.path.join
    pn = os.path.normpath
    src_path = pj(main_path, "src")
    def request(url):
        resp = requests.get(url, timeout = 30)
        if resp.status_code == 200:
            return resp.content
        print("ERROR: " + str(resp.status_code) + " " + resp.reason)
        return None

    class FirstCrowdinClient(CrowdinClient):
        TOKEN = os.getenv("crowdin_token")
        PROJECT_ID = os.getenv("crowdin_project_id")

    client = FirstCrowdinClient()
    build = client.translations.build_project_translation(dict({"skipUntranslatedStrings": True}))["data"]
    status = ''
    while status != 'finished':
        info = client.translations.check_project_build_status(build['id'])
        status = info['data']['status']
        if status != 'finished':
            print(f"Build progress: {info['data']['progress']}")
    download_info = client.translations.download_project_translations(build['id'])
    url = download_info['data']['url']

    os.chdir(main_path)

    needed_files = []
    with tempfile.TemporaryDirectory() as tmpdirname:
        with open(pj(tmpdirname, 'temp.zip'), 'wb') as file:
            file.write(request(url))

        with ZipFile(pj(tmpdirname, "temp.zip"), 'r') as z_object:
            z_object.extractall(pj(tmpdirname))

        os.remove(pj(tmpdirname, "temp.zip"))

        # Copy localizations
        shared_loc_path = pj(tmpdirname, "src", "Localization")
        for root, dirs, files in os.walk(shared_loc_path):
            for filename in files:
                full_file_path = pj(root, filename)
                if os.path.getsize(full_file_path) > 0:
                    relative_path = os.path.relpath(root, shared_loc_path)
                    destination_path = ""

                    common_condition = filename in list_ftl
                    if list_ftl is not list:
                        common_condition = list_ftl in filename

                    if main_ftl in filename:
                        destination_path = pj(src_path, "Localization", relative_path)
                    elif common_condition:
                        destination_path = pj(main_path, "third_party", "CommonLocalization", relative_path)
                    if destination_path != "":
                        if filename not in needed_files:
                            needed_files.append(filename)
                        if not os.path.exists(destination_path):
                            os.makedirs(destination_path)
                        shutil.copy(full_file_path, destination_path)

    # Update active languages
    if update_active_list:
        translated_languages = {}
        files = client.source_files.with_fetch_all().list_files()
        file_ids = []
        for item in files["data"]:
            file = item["data"]

            if file["name"] in needed_files:
                file_ids.append(file["id"])

        for file_id in file_ids:
            progress = client.translation_status.with_fetch_all().get_file_progress(file_id)
            for item in progress["data"]:
                data = item["data"]
                locale = data['language']['locale']
                if locale not in translated_languages:
                    translated_languages[locale] = {
                        "total": 0,
                        "translated": 0
                    }
                translated_languages[locale]["total"] += data["phrases"]["total"]
                translated_languages[locale]["translated"] += data["phrases"]["translated"]

        active_languages = []
        for locale, data in translated_languages.items():
            percent = (data["translated"] / data["total"]) * 100
            if percent > 0:
                print(f"{locale}: Translated {data["translated"]}/{data["total"]} ({percent:.2f}%)")
            if percent >= 75:
                active_languages.append(locale)

        with open(pj(main_path, "make_scripts", "config", "activeLanguages.txt"), 'w', encoding='utf-8') as active_languages_txt:
            for active_language in active_languages:
                active_languages_txt.write(f"{active_language}\n")
