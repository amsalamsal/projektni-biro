# frozen_string_literal: true

require 'json'

module ProjektniBiro
  module SiteDesignPro
    # Traffic signs: an element of type road.traffic_sign carries the chosen sign in the parameter signCode, and
    # the sign's own 3D model (from the user's SketchUp sign set) is the component
    # Assets/Traffic/road.traffic_sign/znakovi/<signCode>.skp, with the insertion point at the foot of the post and
    # the face readable from local -Y (as the sign_post builder). The list of signs is shared/catalog/traffic-signs.json.
    module TrafficSigns
      TYPE_ID = 'road.traffic_sign'
      PARAM = 'signCode'
      NONE = 'none'
      FOLDER = 'Znakovi'

      # The signs (id, name, group, height, front view) from shared/catalog/traffic-signs.json, without the faces.
      def self.catalogue(catalog_dir = CatalogFiles.default_dir)
        @catalogue ||= {}
        @catalogue[catalog_dir] ||= begin
          data = JSON.parse(File.read(File.join(catalog_dir, 'traffic-signs.json'), encoding: 'UTF-8'))
          { 'groups' => data['groups'] || [], 'signs' => (data['signs'] || []).map { |s| s.reject { |k, _| k == 'layers' } } }
        rescue Errno::ENOENT, JSON::ParserError
          { 'groups' => [], 'signs' => [] }
        end
      end

      # Library key of one sign in the 3D model library (several entries share the element type).
      def self.key(id)
        "#{TYPE_ID}:#{id}"
      end

      # Adds the signs to the index of the 3D model library as their own category, one entry per sign with its
      # picture and model; in_model counts placed signs by key. Inserting an entry places road.traffic_sign with
      # signCode = the sign.
      def self.add_to_index(index, in_model = {}, catalog_dir = CatalogFiles.default_dir)
        cat = catalogue(catalog_dir)
        return index if cat['signs'].empty?

        groups = cat['groups'].to_h { |g| [g['id'], g['name']] }
        base = (index['assets'] || []).find { |a| a['assetId'] == TYPE_ID } || {}
        signs = cat['signs'].map do |s|
          f = s['face'] || {}
          base.merge('assetId' => TYPE_ID, 'key' => key(s['id']), 'sign' => s['id'], 'name' => s['name'], 'nameEn' => s['name'],
                     'folder' => FOLDER, 'category' => 'Saobraćajni znakovi', 'subcategory' => groups[s['group']] || s['group'],
                     'geometry' => 'point', 'kind' => 'custom',
                     'dimensions' => { 'x' => ((f['right'].to_f - f['left'].to_f) / 1000.0).round(3), 'y' => 0.1, 'z' => s['height'].to_f },
                     'preview' => "../../../Assets/Traffic/#{TYPE_ID}/znakovi/#{s['id']}.svg",
                     'source' => 'vlastiti SketchUp modeli znakova', 'inModel' => in_model[key(s['id'])] || 0,
                     'hasModel' => File.file?(File.join(dir, "#{s['id']}.skp")))
        end
        index.merge('folders' => (index['folders'] || []) + [{ 'id' => FOLDER, 'name' => 'Saobraćajni znakovi', 'nameEn' => 'Traffic signs', 'count' => signs.length }],
                    'assets' => (index['assets'] || []) + signs)
      end

      def self.dir
        File.expand_path('../Assets/Traffic/road.traffic_sign/znakovi', __dir__)
      end

      # The sign model for an element, or nil (another type, no sign chosen, or a sign this version does not have).
      def self.model_path(element)
        return nil unless element.type_id == TYPE_ID && element.kind == 'point'

        id = element.text(PARAM, NONE).to_s
        return nil if id.empty? || id == NONE || id !~ /\A[a-z0-9-]+\z/

        path = File.join(dir, "#{id}.skp")
        File.file?(path) ? path : nil
      end
    end
  end
end
